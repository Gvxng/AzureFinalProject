using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class BookingApiTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("\"9\"")]
    [InlineData("null")]
    public async Task InvalidBookingResourceSelectionUsesCamelCaseProblemDetails(string resourceId)
    {
        using var client = await api.CreateSignedInClientAsync(0);
        using var payload = new StringContent(
            $$"""{"resourceId":{{resourceId}}}""", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/bookings", payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal("resourceId", Assert.Single(problem!.Errors).Key);
    }
}
