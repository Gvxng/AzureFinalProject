using System.Net;
using CampusResourceBooking.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class StatusPageTests
{
    [Theory]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, "Booking API and database are ready.", null, null)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, "Booking API and database are ready.", "older-api-build", "older-api-build")]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, "Booking services are temporarily unavailable.", "new-api-build", null)]
    public async Task HomePageReportsBookingApiReadiness(
        HttpStatusCode apiStatus, HttpStatusCode pageStatus, string message, string? apiBuild, string? reportedApiBuild)
    {
        using var factory = CreateMvcFactory(apiStatus, apiBuild);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/");

        Assert.Equal(pageStatus, response.StatusCode);
        Assert.Contains(message, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.Contains("X-Booking-Build"));
        var hasApiBuild = response.Headers.TryGetValues("X-Booking-Api-Build", out var values);
        Assert.Equal(reportedApiBuild is not null, hasApiBuild);
        if (reportedApiBuild is not null)
        {
            Assert.Equal(reportedApiBuild, Assert.Single(values!));
        }
    }

    private static WebApplicationFactory<HomeController> CreateMvcFactory(HttpStatusCode statusCode, string? apiBuild)
    {
        return new WebApplicationFactory<HomeController>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services => services.AddHttpClient("BookingApi")
                .ConfigurePrimaryHttpMessageHandler(() => new ReadinessResponseHandler(statusCode, apiBuild)));
        });
    }

    private sealed class ReadinessResponseHandler(HttpStatusCode statusCode, string? apiBuild) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/health/ready", request.RequestUri?.AbsolutePath);
            var response = new HttpResponseMessage(statusCode);
            if (apiBuild is not null)
            {
                response.Headers.Add("X-Booking-Build", apiBuild);
            }

            return Task.FromResult(response);
        }
    }
}
