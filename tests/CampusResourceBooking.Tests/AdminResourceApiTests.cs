using System.Net;
using System.Net.Http.Json;
using System.Text;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class AdminResourceApiTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    private const int MemberIndex = 0;
    private const int AdminIndex = 2;

    [Fact]
    public async Task AdminCreatesAResourceThatMembersSeeInTheCatalog()
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);
        using var member = await api.CreateSignedInClientAsync(MemberIndex);

        using var response = await admin.PostAsJsonAsync("/api/admin/resources",
            new { name = "  Media Lab C-130  ", categoryId = 3, description = "Twelve editing stations." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<ResourceDetail>();
        Assert.NotNull(created);
        Assert.Equal($"/api/resources/{created.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(new ResourceDetail(created.Id, "Media Lab C-130", new CategoryResponse(3, "Lab"), "Twelve editing stations."), created);
        Assert.Equal(created, await member.GetFromJsonAsync<ResourceDetail>($"/api/resources/{created.Id}"));
        var labs = await member.GetFromJsonAsync<List<ResourceSummary>>("/api/resources?search=media&category=3");
        Assert.Equal(created.Id, Assert.Single(labs!).Id);
    }

    [Fact]
    public async Task AdminEditsAResourceAndTheChangesPersist()
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);
        using var member = await api.CreateSignedInClientAsync(MemberIndex);
        var created = await CreateResourceAsync(admin, "Projector P-99");

        using var response = await admin.PutAsJsonAsync($"/api/admin/resources/{created.Id}",
            new { name = "Audiovisual Kit AV-99", categoryId = 5, description = "" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var expected = new ResourceDetail(created.Id, "Audiovisual Kit AV-99", new CategoryResponse(5, "Audiovisual kit"), "");
        Assert.Equal(expected, await response.Content.ReadFromJsonAsync<ResourceDetail>());
        Assert.Equal(expected, await member.GetFromJsonAsync<ResourceDetail>($"/api/resources/{created.Id}"));
        await using var scope = api.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<BookingDbContext>().Resources.AsNoTracking()
            .SingleAsync(resource => resource.Id == created.Id);
        Assert.Equal(("Audiovisual Kit AV-99", 5, ""), (stored.Name, stored.CategoryId, stored.Description));
    }

    [Fact]
    public async Task MemberReceivesForbiddenForBothOperationsAndNothingChanges()
    {
        using var member = await api.CreateSignedInClientAsync(MemberIndex);
        var body = new { name = "Member Room", categoryId = 2, description = "" };

        using var create = await member.PostAsJsonAsync("/api/admin/resources", body);
        using var update = await member.PutAsJsonAsync("/api/admin/resources/1", body);

        foreach (var response in new[] { create, update })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        var classroom = await member.GetFromJsonAsync<ResourceDetail>("/api/resources/1");
        Assert.Equal("Classroom A-101", classroom!.Name);
        Assert.Empty((await member.GetFromJsonAsync<List<ResourceSummary>>("/api/resources?search=Member Room"))!);
    }

    [Theory]
    [InlineData("POST", "/api/admin/resources")]
    [InlineData("PUT", "/api/admin/resources/1")]
    public async Task AnonymousCallerReceivesUnauthorized(string method, string path)
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = JsonContent.Create(new { name = "Room", categoryId = 1, description = "" })
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("""{"name":"   ","categoryId":1,"description":""}""", "name")]
    [InlineData("""{"categoryId":1,"description":""}""", "name")]
    [InlineData("""{"name":"Room","categoryId":0,"description":""}""", "categoryId")]
    [InlineData("""{"name":"Room","categoryId":99,"description":""}""", "categoryId")]
    [InlineData("""{"name":"Room","categoryId":"2","description":""}""", "categoryId")]
    [InlineData("""{"name":"Room","categoryId":1}""", "description")]
    [InlineData("""{"name":"Room","categoryId":1,"description":null}""", "description")]
    public async Task InvalidWriteBodyReturnsFieldValidationProblem(string json, string expectedField)
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);

        foreach (var (method, path) in new[] { (HttpMethod.Post, "/api/admin/resources"), (HttpMethod.Put, "/api/admin/resources/1") })
        {
            using var request = new HttpRequestMessage(method, path)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

            using var response = await admin.SendAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
            Assert.Equal(expectedField, Assert.Single(problem!.Errors).Key);
        }
    }

    [Fact]
    public async Task TooLongNameAndDescriptionAreRejected()
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);

        using var response = await admin.PostAsJsonAsync("/api/admin/resources",
            new { name = new string('a', 101), categoryId = 1, description = new string('b', 501) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["description", "name"], problem!.Errors.Keys.Order());
    }

    [Theory]
    [InlineData("0", HttpStatusCode.BadRequest)]
    [InlineData("abc", HttpStatusCode.BadRequest)]
    [InlineData("9999", HttpStatusCode.NotFound)]
    public async Task EditOfAnInvalidOrUnknownIdIsRejected(string id, HttpStatusCode expected)
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);

        using var response = await admin.PutAsJsonAsync($"/api/admin/resources/{id}",
            new { name = "Room", categoryId = 1, description = "" });

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task EditOfARetiredResourceReturnsConflictAndKeepsTheRow()
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);
        var created = await CreateResourceAsync(admin, "Retired Room");
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
            (await context.Resources.SingleAsync(resource => resource.Id == created.Id)).IsRetired = true;
            await context.SaveChangesAsync();
        }

        using var response = await admin.PutAsJsonAsync($"/api/admin/resources/{created.Id}",
            new { name = "Renamed Room", categoryId = 1, description = "" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("This resource has been retired and can no longer be edited.", problem!.Title);
        await using var check = api.Services.CreateAsyncScope();
        var stored = await check.ServiceProvider.GetRequiredService<BookingDbContext>().Resources.AsNoTracking()
            .SingleAsync(resource => resource.Id == created.Id);
        Assert.Equal("Retired Room", stored.Name);
    }

    private static async Task<ResourceDetail> CreateResourceAsync(HttpClient admin, string name)
    {
        using var response = await admin.PostAsJsonAsync("/api/admin/resources",
            new { name, categoryId = 4, description = "Created by a test." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ResourceDetail>())!;
    }
}
