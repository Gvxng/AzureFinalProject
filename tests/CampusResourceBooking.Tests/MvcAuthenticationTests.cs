using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Mvc.Controllers;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class MvcAuthenticationTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    private const string AuthCookie = "__Host-CampusResourceBooking.Auth";

    [Theory]
    [InlineData(0, "Member")]
    [InlineData(2, "Admin")]
    public async Task NormalSignInUsesAnOpaqueCookieAndForwardsServerSideToken(int accountIndex, string role)
    {
        var apiRequests = new RecordingApiHandler(api.Server.CreateHandler());
        using var mvc = CreateMvc(apiRequests);
        using var browser = CreateBrowser(mvc);
        var path = $"/Account/{role}";

        using var anonymous = await browser.GetAsync(path);
        var loginPath = LoginRedirect(anonymous);
        Assert.Contains($"ReturnUrl=%2FAccount%2F{role}", loginPath, StringComparison.OrdinalIgnoreCase);
        using var login = await SignInAsync(browser, api.Accounts[accountIndex], loginPath);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal(path, login.Headers.Location?.OriginalString);
        var cookie = GetAuthCookie(login);
        Assert.True(cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.InRange(cookie.Expires!.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));

        var store = mvc.Services.GetRequiredService<ITicketStore>();
        var ticket = await store.RetrieveAsync(GetSessionKey(mvc, cookie));
        Assert.NotNull(ticket);
        var token = ticket.Properties.GetTokenValue(BookingApiClient.AccessTokenName);
        Assert.False(string.IsNullOrEmpty(token));

        using var page = await browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains($"<h1>{role} access</h1>", html);
        Assert.False(html.Contains(token, StringComparison.Ordinal));
        Assert.False((await login.Content.ReadAsStringAsync()).Contains(token, StringComparison.Ordinal));
        Assert.False(cookie.Value.Value!.Contains(token, StringComparison.Ordinal));
        var authorization = Assert.IsType<AuthenticationHeaderValue>(apiRequests.ForwardedAuthorization);
        Assert.True(authorization.Scheme == "Bearer" && authorization.Parameter == token, "MVC must forward its server-side token.");

        if (role == "Member")
        {
            using var admin = await browser.GetAsync("/Account/Admin");
            Assert.Equal(HttpStatusCode.Redirect, admin.StatusCode);
            Assert.Contains("/Account/AccessDenied", admin.Headers.Location!.AbsolutePath);
            using var denied = await browser.GetAsync(admin.Headers.Location);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
    }

    [Fact]
    public async Task ExternalReturnUrlFallsBackToHome()
    {
        using var mvc = CreateMvc(api.Server.CreateHandler());
        using var browser = CreateBrowser(mvc);

        using var response = await SignInAsync(browser, api.Accounts[0], "/Account/Login?returnUrl=https%3A%2F%2Fexample.test");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrExpiredServerAuthenticationStartsSignIn(bool expired)
    {
        var clock = new TestClock();
        using var mvc = CreateMvc(api.Server.CreateHandler(), clock);
        using var browser = CreateBrowser(mvc);
        using var login = await SignInAsync(browser, api.Accounts[0], "/Account/Login");
        var cookie = GetAuthCookie(login);
        var sessions = mvc.Services.GetRequiredService<ITicketStore>();
        var key = GetSessionKey(mvc, cookie);
        if (expired)
        {
            var ticket = await sessions.RetrieveAsync(key);
            Assert.NotNull(ticket);
            clock.UtcNow = ticket.Properties.ExpiresUtc!.Value.AddSeconds(1);
        }
        else
        {
            await sessions.RemoveAsync(key);
        }

        using var protectedPage = await browser.GetAsync("/Account/Member");

        LoginRedirect(protectedPage);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task UpstreamAuthenticationFailuresHaveDifferentMvcOutcomes(HttpStatusCode apiStatus)
    {
        using var mvc = CreateMvc(new RecordingApiHandler(api.Server.CreateHandler(), apiStatus));
        using var browser = CreateBrowser(mvc);
        using var login = await SignInAsync(browser, api.Accounts[2], "/Account/Login");
        var cookie = GetAuthCookie(login);
        var sessions = mvc.Services.GetRequiredService<ITicketStore>();
        var key = GetSessionKey(mvc, cookie);

        using var protectedPage = await browser.GetAsync("/Account/Admin");

        if (apiStatus == HttpStatusCode.Unauthorized)
        {
            var loginPath = LoginRedirect(protectedPage);
            Assert.Null(await sessions.RetrieveAsync(key));
            Assert.Empty(GetAuthCookie(protectedPage).Value.Value!);
            using var loginPage = await browser.GetAsync(loginPath);
            Assert.Equal(HttpStatusCode.OK, loginPage.StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Forbidden, protectedPage.StatusCode);
            Assert.Null(protectedPage.Headers.Location);
            Assert.Contains("Access denied", await protectedPage.Content.ReadAsStringAsync());
            Assert.NotNull(await sessions.RetrieveAsync(key));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    public async Task LoginAndLogoutRejectMissingOrInvalidAntiforgeryToken(string? suppliedToken)
    {
        using var mvc = CreateMvc(api.Server.CreateHandler());
        using var browser = CreateBrowser(mvc);
        var account = api.Accounts[0];
        var fields = new Dictionary<string, string> { ["Email"] = account.Email, ["Password"] = account.Password };
        using var invalidLogin = await PostFormAsync(browser, "/Account/Login", fields, suppliedToken);
        Assert.Equal(HttpStatusCode.BadRequest, invalidLogin.StatusCode);
        using var login = await SignInAsync(browser, account, "/Account/Login");
        GetAuthCookie(login);

        using var invalidLogout = await PostFormAsync(browser, "/Account/Logout", [], suppliedToken);

        Assert.Equal(HttpStatusCode.BadRequest, invalidLogout.StatusCode);
        using var member = await browser.GetAsync("/Account/Member");
        Assert.Equal(HttpStatusCode.OK, member.StatusCode);
    }

    [Fact]
    public async Task ValidLogoutRemovesCookieAndRejectsReplayOfLoggedOutSession()
    {
        using var mvc = CreateMvc(api.Server.CreateHandler());
        using var browser = CreateBrowser(mvc);
        using var login = await SignInAsync(browser, api.Accounts[0], "/Account/Login");
        var cookie = GetAuthCookie(login);
        var key = GetSessionKey(mvc, cookie);
        using var logoutByGet = await browser.GetAsync("/Account/Logout");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, logoutByGet.StatusCode);
        var token = await GetAntiforgeryTokenAsync(browser, "/Account/Member");

        using var logout = await PostFormAsync(browser, "/Account/Logout", [], token);

        LoginRedirect(logout);
        Assert.Empty(GetAuthCookie(logout).Value.Value!);
        Assert.Null(await mvc.Services.GetRequiredService<ITicketStore>().RetrieveAsync(key));
        using var anonymous = await browser.GetAsync("/Account/Member");
        LoginRedirect(anonymous);
        using var replayBrowser = mvc.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false
        });
        replayBrowser.DefaultRequestHeaders.Add("Cookie", $"{AuthCookie}={cookie.Value}");
        using var replay = await replayBrowser.GetAsync("/Account/Member");
        LoginRedirect(replay);
    }

    private static WebApplicationFactory<HomeController> CreateMvc(HttpMessageHandler handler, TimeProvider? clock = null) =>
        new WebApplicationFactory<HomeController>().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient("BookingApi").ConfigurePrimaryHttpMessageHandler(() => handler);
            if (clock is not null)
            {
                services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,
                    options => options.TimeProvider = clock);
            }
        }));

    private static HttpClient CreateBrowser(WebApplicationFactory<HomeController> mvc) => mvc.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
    });

    private static string LoginRedirect(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.Contains("/Account/Login", location);
        return location;
    }

    private static SetCookieHeaderValue GetAuthCookie(HttpResponseMessage response) => Assert.Single(
        SetCookieHeaderValue.ParseList(response.Headers.GetValues("Set-Cookie").ToList()), cookie => cookie.Name == AuthCookie);

    private static string GetSessionKey(WebApplicationFactory<HomeController> mvc, SetCookieHeaderValue cookie)
    {
        var options = mvc.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var reference = options.TicketDataFormat.Unprotect(cookie.Value.Value!);
        Assert.NotNull(reference);
        Assert.Empty(reference.Properties.GetTokens());
        var sessionClaim = Assert.Single(reference.Principal.Claims);
        Assert.StartsWith("booking-auth:", sessionClaim.Value);
        return sessionClaim.Value;
    }

    private static async Task<HttpResponseMessage> SignInAsync(HttpClient browser, SeedAccount account, string path)
    {
        var token = await GetAntiforgeryTokenAsync(browser, path);
        var query = new Uri(browser.BaseAddress!, path).Query;
        QueryHelpers.ParseQuery(query).TryGetValue("returnUrl", out var returnUrl);
        return await PostFormAsync(browser, "/Account/Login", new Dictionary<string, string>
        {
            ["Email"] = account.Email, ["Password"] = account.Password, ["ReturnUrl"] = returnUrl.ToString()
        }, token);
    }

    private static async Task<string> GetAntiforgeryTokenAsync(HttpClient browser, string path)
    {
        using var page = await browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        var match = Regex.Match(html, "<input[^>]+name=\"__RequestVerificationToken\"[^>]+value=\"([^\"]+)\"");
        Assert.True(match.Success, "The form should render an antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient browser, string path, Dictionary<string, string> fields, string? token)
    {
        if (token is not null)
        {
            fields["__RequestVerificationToken"] = token;
        }

        using var content = new FormUrlEncodedContent(fields);
        return await browser.PostAsync(path, content);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class RecordingApiHandler(HttpMessageHandler innerHandler, HttpStatusCode? forcedStatus = null)
        : DelegatingHandler(innerHandler)
    {
        public AuthenticationHeaderValue? ForwardedAuthorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                ForwardedAuthorization = request.Headers.Authorization;
                if (forcedStatus is { } status)
                {
                    return Task.FromResult(new HttpResponseMessage(status));
                }
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
