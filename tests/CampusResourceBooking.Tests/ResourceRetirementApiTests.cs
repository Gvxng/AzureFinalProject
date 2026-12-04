using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ResourceRetirementApiTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Fact]
    public async Task MemberCannotRetireAResource()
    {
        using var member = await api.CreateSignedInClientAsync(0);

        using var response = await member.DeleteAsync("/api/admin/resources/1");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("abc")]
    public async Task InvalidRetirementIdReturnsValidationProblem(string id)
    {
        using var admin = await api.CreateSignedInClientAsync(2);

        using var response = await admin.DeleteAsync($"/api/admin/resources/{id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal("id", Assert.Single(problem!.Errors).Key);
    }
}
