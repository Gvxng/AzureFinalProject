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
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, "Booking API and database are ready.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable, "Booking services are temporarily unavailable.")]
    public async Task HomePageReportsBookingApiReadiness(
        HttpStatusCode apiStatus, HttpStatusCode pageStatus, string message)
    {
        using var factory = CreateMvcFactory(apiStatus);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/");

        Assert.Equal(pageStatus, response.StatusCode);
        Assert.Contains(message, await response.Content.ReadAsStringAsync());
    }

    private static WebApplicationFactory<HomeController> CreateMvcFactory(HttpStatusCode statusCode)
    {
        return new WebApplicationFactory<HomeController>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services => services.AddHttpClient("BookingApi")
                .ConfigurePrimaryHttpMessageHandler(() => new ReadinessResponseHandler(statusCode)));
        });
    }

    private sealed class ReadinessResponseHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/health/ready", request.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(statusCode));
        }
    }
}
