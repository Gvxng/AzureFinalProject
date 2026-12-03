using System.Globalization;
using System.Net;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class BookingMvcTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Fact]
    public async Task BookingFormShowsApiValidationAndPreservesTheRequestedTimes()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[0]);

        var token = await AuthenticatedMvc.GetAntiforgeryTokenAsync(browser, "/Bookings/Create/10");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Date"] = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["StartTime"] = "09:00",
            ["EndTime"] = "09:15",
            ["__RequestVerificationToken"] = token
        });

        using var response = await browser.PostAsync("/Bookings/Create/10", form);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Study Room 2", html);
        Assert.Contains("Choose an end time at least 30 minutes after the start on the same day.", html);
        Assert.Contains("value=\"09:15\"", html);
    }
}
