using System.Net;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class AdminBookingTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task MemberCannotDecideBookingThroughApi(string action)
    {
        using var client = await api.CreateSignedInClientAsync(0);

        using var response = await client.PostAsync($"/api/admin/bookings/1/{action}", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("Approve")]
    [InlineData("Reject")]
    public async Task AdminDecisionRequiresAntiforgery(string action)
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[2]);

        using var response = await browser.PostAsync($"/AdminBookings/{action}/1", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
