using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api/auth")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AuthController(
    UserManager<IdentityUser> users,
    SignInManager<IdentityUser> signIn,
    JwtTokenService tokens,
    IdentityInitializationService identity) : ControllerBase
{
    [HttpPost("token")]
    [AllowAnonymous]
    public async Task<ActionResult<TokenResponse>> Token(TokenRequest request)
    {
        if (!identity.IsInitialized)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Sign-in is temporarily unavailable.");
        }

        var user = await users.FindByEmailAsync(request.Email);
        if (user is null || !(await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true)).Succeeded)
        {
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid email or password.");
        }

        var roles = await users.GetRolesAsync(user);
        return Ok(tokens.Issue(user.Id, roles.ToArray()));
    }

    [HttpGet("member")]
    [Authorize(Roles = "Member,Admin")]
    public IActionResult Member() => NoContent();

    [HttpGet("admin")]
    [Authorize(Roles = "Admin")]
    public IActionResult Admin() => NoContent();
}
