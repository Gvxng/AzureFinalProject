using System.Net;
using System.Security.Claims;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AccountController(BookingApiClient bookingApi, TimeProvider clock) : Controller
{
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl) => User.Identity?.IsAuthenticated == true
        ? RedirectAfterLogin(returnUrl)
        : View(new LoginForm { ReturnUrl = returnUrl });

    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> Login(LoginForm form, CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectAfterLogin(form.ReturnUrl);
        }

        if (!ModelState.IsValid)
        {
            return View(form);
        }

        // Use the request start, rounded like JWT timestamps, to keep the cookie from outliving the token.
        var requestedAt = DateTimeOffset.FromUnixTimeSeconds(clock.GetUtcNow().ToUnixTimeSeconds());
        var (status, token) = await bookingApi.SignInAsync(form.Email, form.Password, cancellationToken);

        if (status == HttpStatusCode.Unauthorized)
        {
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(form);
        }

        if (token is null)
        {
            return LoginUnavailable(form);
        }

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, token.UserId) };
        claims.AddRange(token.Roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        var properties = new AuthenticationProperties
        {
            IsPersistent = true,
            ExpiresUtc = requestedAt.AddSeconds(token.ExpiresInSeconds)
        };
        properties.StoreTokens([new AuthenticationToken { Name = BookingApiClient.AccessTokenName, Value = token.AccessToken }]);
        await HttpContext.SignInAsync(principal, properties);
        return RedirectAfterLogin(form.ReturnUrl);
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [Authorize(Roles = "Member,Admin")]
    public async Task<IActionResult> Member(CancellationToken cancellationToken) =>
        await ShowAccessAsync("Member", await bookingApi.CheckMemberAccessAsync(cancellationToken));

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Admin(CancellationToken cancellationToken) =>
        await ShowAccessAsync("Admin", await bookingApi.CheckAdminAccessAsync(cancellationToken));

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View(nameof(AccessDenied));
    }

    private async Task<IActionResult> ShowAccessAsync(string role, HttpStatusCode status)
    {
        if (status == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync();
            return Challenge();
        }

        return status switch
        {
            HttpStatusCode.NoContent => View("RoleAccess", role),
            HttpStatusCode.Forbidden => AccessDenied(),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable)
        };
    }

    private IActionResult LoginUnavailable(LoginForm form)
    {
        ModelState.AddModelError(string.Empty, "Sign-in is temporarily unavailable. Try again later.");
        var view = View(nameof(Login), form);
        view.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return view;
    }

    private IActionResult RedirectAfterLogin(string? returnUrl) => Url.IsLocalUrl(returnUrl)
        ? LocalRedirect(returnUrl)
        : RedirectToAction(nameof(HomeController.Index), "Home");
}
