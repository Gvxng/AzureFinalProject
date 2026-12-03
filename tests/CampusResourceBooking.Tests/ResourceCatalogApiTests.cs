using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ResourceCatalogApiTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Fact]
    public async Task SeedCreatesTwentyActiveResourcesInTheAgreedCategories()
    {
        using var client = await CreateSignedInClientAsync(0);

        var resources = await client.GetFromJsonAsync<List<ResourceSummary>>("/api/resources");

        Assert.NotNull(resources);
        Assert.Equal(20, resources.Count);
        var counts = resources.GroupBy(resource => resource.Category.Name)
            .ToDictionary(group => group.Key, group => group.Count());
        Assert.Equal(8, counts["Classroom"]);
        Assert.Equal(4, counts["Study room"]);
        Assert.Equal(2, counts["Lab"]);
        Assert.Equal(4, counts["Projector"]);
        Assert.Equal(2, counts["Audiovisual kit"]);
    }

    [Theory]
    [InlineData("study", null, 4)]
    [InlineData("STUDY ROOM", 2, 4)]
    [InlineData("room", 2, 4)]
    [InlineData("Classroom", 2, 0)]
    [InlineData(null, 3, 2)]
    [InlineData("  P-0  ", 4, 4)]
    public async Task NameAndCategoryFiltersWorkTogether(string? search, int? category, int expectedCount)
    {
        using var client = await CreateSignedInClientAsync(0);
        var url = $"/api/resources?search={Uri.EscapeDataString(search ?? "")}&category={category}";

        var resources = await client.GetFromJsonAsync<List<ResourceSummary>>(url);

        Assert.NotNull(resources);
        Assert.Equal(expectedCount, resources.Count);
        Assert.All(resources, resource =>
        {
            if (search is not null)
            {
                Assert.Contains(search.Trim(), resource.Name, StringComparison.OrdinalIgnoreCase);
            }

            if (category is not null)
            {
                Assert.Equal(category, resource.Category.Id);
            }
        });
    }

    [Fact]
    public async Task NoMatchReturnsAnEmptyArray()
    {
        using var client = await CreateSignedInClientAsync(0);

        using var response = await client.GetAsync("/api/resources?search=does-not-exist");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task MemberAndAdminCanOpenResourceDetails(int accountIndex)
    {
        using var client = await CreateSignedInClientAsync(accountIndex);

        var resource = await client.GetFromJsonAsync<ResourceDetail>("/api/resources/10");

        Assert.Equal(new ResourceDetail(10, "Study Room 2", new CategoryResponse(2, "Study room"), "Seats four."), resource);
    }

    [Fact]
    public async Task UnknownOrRetiredResourceReturnsNotFoundAndLeavesTheList()
    {
        using var client = await CreateSignedInClientAsync(0);
        await SetRetiredAsync(19, true);

        try
        {
            using var retired = await client.GetAsync("/api/resources/19");
            using var unknown = await client.GetAsync("/api/resources/999");
            var list = await client.GetFromJsonAsync<List<ResourceSummary>>("/api/resources?category=5");

            Assert.Equal(HttpStatusCode.NotFound, retired.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal("application/problem+json", unknown.Content.Headers.ContentType?.MediaType);
            Assert.Equal(20, Assert.Single(list!).Id);
        }
        finally
        {
            await SetRetiredAsync(19, false);
        }
    }

    [Fact]
    public async Task CategoriesListIncludesAllFiveSeededCategories()
    {
        using var client = await CreateSignedInClientAsync(0);

        var categories = await client.GetFromJsonAsync<List<CategoryResponse>>("/api/categories");

        Assert.Equal(["Classroom", "Study room", "Lab", "Projector", "Audiovisual kit"],
            categories!.Select(category => category.Name));
    }

    [Theory]
    [InlineData("/api/resources")]
    [InlineData("/api/resources/1")]
    [InlineData("/api/categories")]
    public async Task CatalogRequiresSignInAndReturnsProblemDetails(string path)
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        var problem = await ReadProblemAsync(response);
        Assert.Equal(401, problem.Status);
        Assert.Equal("Sign in to access this resource.", problem.Title);
    }

    [Fact]
    public async Task SignedInAccountWithoutCampusRoleIsForbiddenWithProblemDetails()
    {
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateTokenWithoutRole());

        using var response = await client.GetAsync("/api/resources");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await ReadProblemAsync(response);
        Assert.Equal(403, problem.Status);
        Assert.Equal("Your account is not allowed to perform this action.", problem.Title);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("\"9\"")]
    [InlineData("null")]
    public async Task InvalidBookingResourceSelectionUsesCamelCaseProblemDetails(string resourceId)
    {
        using var client = await CreateSignedInClientAsync(0);
        using var payload = new StringContent(
            $$"""{"resourceId":{{resourceId}}}""", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/bookings", payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal("resourceId", Assert.Single(problem!.Errors).Key);
    }

    [Fact]
    public async Task InvalidCategoryIdReturnsValidationProblem()
    {
        using var client = await CreateSignedInClientAsync(0);

        using var response = await client.GetAsync("/api/resources?category=0");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["Select a valid resource category."], problem!.Errors["category"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ZeroOrNegativeResourceIdReturnsValidationProblem(int id)
    {
        using var client = await CreateSignedInClientAsync(0);

        using var response = await client.GetAsync($"/api/resources/{id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["The resource ID must be a positive integer."], problem!.Errors["id"]);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("99999999999")]
    public async Task NonNumericOrTooLargeResourceIdReturnsValidationProblem(string id)
    {
        using var client = await CreateSignedInClientAsync(0);

        using var response = await client.GetAsync($"/api/resources/{id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(400, problem!.Status);
        Assert.NotEmpty(problem.Errors["id"]);
    }

    private static async Task<ProblemDetails> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        return Assert.IsType<ProblemDetails>(problem);
    }

    // A correctly signed token for an account that has neither the Member nor the Admin role.
    private string CreateTokenWithoutRole()
    {
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: AuthApiFactory.Issuer,
            audience: AuthApiFactory.Audience,
            claims: [new Claim(ClaimTypes.NameIdentifier, "account-without-role")],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(api.SigningKey)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private async Task<HttpClient> CreateSignedInClientAsync(int accountIndex)
    {
        var client = api.CreateClient();
        var account = api.Accounts[accountIndex];
        using var response = await client.PostAsJsonAsync("/api/auth/token",
            new TokenRequest { Email = account.Email, Password = account.Password });
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
        return client;
    }

    private async Task SetRetiredAsync(int id, bool retired)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var resource = await context.Resources.SingleAsync(resource => resource.Id == id);
        resource.IsRetired = retired;
        await context.SaveChangesAsync();
    }
}
