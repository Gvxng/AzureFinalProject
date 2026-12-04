using System.Net;
using System.Text.RegularExpressions;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CampusResourceBooking.Tests;

internal static class AuthenticatedMvc
{
    public static WebApplicationFactory<HomeController> CreateFactory(
        AuthApiFactory api, Action<IServiceCollection>? configureServices = null) =>
        new WebApplicationFactory<HomeController>().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient("BookingApi").ConfigurePrimaryHttpMessageHandler(() => api.Server.CreateHandler());
            configureServices?.Invoke(services);
        }));

    public static HttpClient CreateBrowser(WebApplicationFactory<HomeController> mvc) =>
        mvc.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });

    public static async Task SignInAsync(HttpClient browser, SeedAccount account)
    {
        var token = await GetAntiforgeryTokenAsync(browser, "/Account/Login");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = account.Email,
            ["Password"] = account.Password,
            ["__RequestVerificationToken"] = token
        });

        using var response = await browser.PostAsync("/Account/Login", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    public static async Task<string> GetAntiforgeryTokenAsync(HttpClient browser, string path)
    {
        var page = await browser.GetStringAsync(path);
        var token = Regex.Match(page, "<input[^>]+name=\"__RequestVerificationToken\"[^>]+value=\"([^\"]+)\"");
        Assert.True(token.Success, "The form should render an antiforgery token.");
        return WebUtility.HtmlDecode(token.Groups[1].Value);
    }
}
