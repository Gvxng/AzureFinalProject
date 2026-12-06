using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class AdminResourceMvcTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    private const int AdminIndex = 2;

    [Fact]
    public async Task AdminCreatesAResourceThroughTheFormAndSeesItInTheCatalog()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[AdminIndex]);
        Assert.Contains("Add a resource", await browser.GetStringAsync("/Resources"));

        using var response = await PostFormAsync(browser, "/AdminResources/Create", new()
        {
            ["Name"] = "Seminar Room S-1",
            ["CategoryId"] = "2",
            ["Description"] = "Seats twelve around one table."
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var detailsPath = response.Headers.Location!.OriginalString;
        Assert.Matches("^/Resources/Details/[0-9]+$", detailsPath);
        var details = await browser.GetStringAsync(detailsPath);
        Assert.Contains("<h1>Seminar Room S-1</h1>", details);
        Assert.Contains("Resource created.", details);
        Assert.Contains("Study room", details);
        Assert.Contains("Seats twelve around one table.", details);
        Assert.Contains("Seminar Room S-1", await browser.GetStringAsync("/Resources?search=seminar&category=2"));
    }

    [Fact]
    public async Task AdminEditsAResourceThroughTheFormAndSeesTheUpdatedDetails()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[AdminIndex]);
        using var created = await PostFormAsync(browser, "/AdminResources/Create", new()
        {
            ["Name"] = "Projector P-50", ["CategoryId"] = "4", ["Description"] = ""
        });
        var id = Regex.Match(created.Headers.Location!.OriginalString, "[0-9]+$").Value;
        var editPage = await browser.GetStringAsync($"/AdminResources/Edit/{id}");
        Assert.Contains("value=\"Projector P-50\"", editPage);
        Assert.Contains("<option selected=\"selected\" value=\"4\">Projector</option>", editPage);

        using var response = await PostFormAsync(browser, $"/AdminResources/Edit/{id}", new()
        {
            ["Name"] = "Projector P-51", ["CategoryId"] = "4", ["Description"] = "Now with a remote."
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/Resources/Details/{id}", response.Headers.Location!.OriginalString);
        var details = await browser.GetStringAsync($"/Resources/Details/{id}");
        Assert.Contains("<h1>Projector P-51</h1>", details);
        Assert.Contains("Resource updated.", details);
        Assert.Contains("Now with a remote.", details);
        Assert.DoesNotContain("Projector P-50", await browser.GetStringAsync("/Resources?category=4"));
    }

    [Fact]
    public async Task InvalidFormStaysOnThePageWithFieldErrorsAndTheUsersInput()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[AdminIndex]);

        using var response = await PostFormAsync(browser, "/AdminResources/Create", new()
        {
            ["Name"] = "", ["CategoryId"] = "", ["Description"] = "Kept description"
        });
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<h1>Add a resource</h1>", html);
        Assert.Contains("Enter a resource name.", html);
        Assert.Contains("Select a category.", html);
        Assert.Contains("Kept description", html);
        Assert.Contains("<option value=\"5\">Audiovisual kit</option>", html);
    }

    [Fact]
    public async Task AdminRetirementRequiresPostAndAntiforgery()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[AdminIndex]);
        var path = "/AdminResources/Retire/1";

        Assert.Contains("Retire resource", await browser.GetStringAsync(path));
        Assert.NotEmpty(await AuthenticatedMvc.GetAntiforgeryTokenAsync(browser, path));
        using var response = await browser.PostAsync(path, null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var active = await browser.GetAsync("/Resources/Details/1");
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
    }

    // Opens the form first to read its antiforgery token, then submits the fields.
    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient browser, string path, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = await AuthenticatedMvc.GetAntiforgeryTokenAsync(browser, path);
        using var content = new FormUrlEncodedContent(fields);
        return await browser.PostAsync(path, content);
    }
}
