using System.Net;
using System.Text.RegularExpressions;
using CampusResourceBooking.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ResourceCatalogMvcTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Fact]
    public async Task AnonymousVisitorIsSentToSignIn()
    {
        using var mvc = CreateMvc();
        using var browser = CreateBrowser(mvc);

        using var response = await browser.GetAsync("/Resources");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task SignedInUserSeesTheActiveCatalogAndCategoryChoices(int accountIndex)
    {
        using var mvc = CreateMvc();
        using var browser = CreateBrowser(mvc);
        await SignInAsync(browser, accountIndex);

        var html = await browser.GetStringAsync("/Resources");

        Assert.Contains("20 active resource(s) found.", html);
        Assert.Contains("Classroom A-101", html);
        Assert.Contains("<option value=\"5\">Audiovisual kit</option>", html);
    }

    [Fact]
    public async Task NameAndCategoryFiltersCombineAndKeepTheirValues()
    {
        using var mvc = CreateMvc();
        using var browser = CreateBrowser(mvc);
        await SignInAsync(browser, 0);

        var html = await browser.GetStringAsync("/Resources?search=room&category=2");

        Assert.Contains("4 active resource(s) found.", html);
        Assert.Contains("Study Room 1", html);
        Assert.DoesNotContain("Classroom A-101", html);
        Assert.Contains("value=\"room\"", html);
        Assert.Contains("<option selected=\"selected\" value=\"2\">Study room</option>", html);
    }

    [Theory]
    [InlineData("abc", "The value &#x27;abc&#x27; is not valid for Category.")]
    [InlineData("0", "Select a valid category.")]
    [InlineData("999", "Select a valid category.")]
    public async Task InvalidCategoryStaysOnTheCatalogWithAVisibleError(string category, string expectedMessage)
    {
        using var mvc = CreateMvc();
        using var browser = CreateBrowser(mvc);
        await SignInAsync(browser, 0);

        using var response = await browser.GetAsync($"/Resources?search=study&category={category}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<h1>Resource catalog</h1>", html);
        Assert.Contains(expectedMessage, html);
        Assert.Contains("Correct the filters above, then search again.", html);
        Assert.Contains("value=\"study\"", html);
        Assert.Contains("<option value=\"2\">Study room</option>", html);
        Assert.DoesNotContain("Study Room 1", html);
    }

    [Fact]
    public async Task NoMatchShowsAHelpfulEmptyMessage()
    {
        using var mvc = CreateMvc();
        using var browser = CreateBrowser(mvc);
        await SignInAsync(browser, 0);

        var html = await browser.GetStringAsync("/Resources?search=does-not-exist");

        Assert.Contains("No active resources match your search.", html);
    }

    [Fact]
    public async Task DetailsPageShowsDescriptionAndUnknownResourceIsNotFound()
    {
        using var mvc = CreateMvc();
        using var browser = CreateBrowser(mvc);
        await SignInAsync(browser, 0);

        var html = await browser.GetStringAsync("/Resources/Details/10");
        using var unknown = await browser.GetAsync("/Resources/Details/999");

        Assert.Contains("<h1>Study Room 2</h1>", html);
        Assert.Contains("Seats four.", html);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task BookingFormShowsApiValidationAndPreservesTheRequestedTimes()
    {
        using var mvc = CreateMvc();
        using var browser = CreateBrowser(mvc);
        await SignInAsync(browser, 0);

        var page = await browser.GetStringAsync("/Bookings/Create/10");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]+value=\"([^\"]+)\"").Groups[1].Value;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Date"] = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["StartTime"] = "09:00",
            ["EndTime"] = "09:15",
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token)
        });

        using var response = await browser.PostAsync("/Bookings/Create/10", form);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Study Room 2", html);
        Assert.Contains("Choose an end time at least 30 minutes after the start on the same day.", html);
        Assert.Contains("value=\"09:15\"", html);
        Assert.Contains("You have no booking requests yet.", await browser.GetStringAsync("/Bookings"));
    }

    private WebApplicationFactory<HomeController> CreateMvc() =>
        new WebApplicationFactory<HomeController>().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddHttpClient("BookingApi").ConfigurePrimaryHttpMessageHandler(() => api.Server.CreateHandler())));

    private static HttpClient CreateBrowser(WebApplicationFactory<HomeController> mvc) =>
        mvc.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private async Task SignInAsync(HttpClient browser, int accountIndex)
    {
        var account = api.Accounts[accountIndex];
        var loginPage = await browser.GetStringAsync("/Account/Login");
        var token = Regex.Match(loginPage, "name=\"__RequestVerificationToken\"[^>]+value=\"([^\"]+)\"").Groups[1].Value;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = account.Email,
            ["Password"] = account.Password,
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token)
        });

        using var response = await browser.PostAsync("/Account/Login", form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
}
