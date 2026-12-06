using System.Net;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ResourceCatalogMvcTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Fact]
    public async Task NameAndCategoryFiltersCombineAndKeepTheirValues()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[0]);

        var html = await browser.GetStringAsync("/Resources?search=room&category=2");

        Assert.Contains("4 active resource(s) found.", html);
        Assert.Contains("Study Room 1", html);
        Assert.DoesNotContain("Classroom A-101", html);
        Assert.Contains("value=\"room\"", html);
        Assert.Contains("<option selected=\"selected\" value=\"2\">Study room</option>", html);
    }
}
