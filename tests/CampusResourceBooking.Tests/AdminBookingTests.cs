using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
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
    [InlineData("approve", "0")]
    [InlineData("approve", "-1")]
    [InlineData("approve", "abc")]
    [InlineData("approve", "2147483648")]
    [InlineData("reject", "0")]
    [InlineData("reject", "-1")]
    [InlineData("reject", "abc")]
    [InlineData("reject", "2147483648")]
    public async Task InvalidBookingIdReturns400ProblemDetails(string action, string id)
    {
        using var client = await api.CreateSignedInClientAsync(2);

        using var response = await client.PostAsync($"/api/admin/bookings/{id}/{action}", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotEmpty(problem!.Errors["id"]);
    }

    [Theory]
    [InlineData("Approve", "abc")]
    [InlineData("Reject", "0")]
    public async Task InvalidReviewFormRedirectsWithAValidationMessage(string action, string id)
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[2]);
        var token = await AuthenticatedMvc.GetAntiforgeryTokenAsync(browser, "/AdminBookings");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        });

        using var response = await browser.PostAsync($"/AdminBookings/{action}/{id}", form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var queue = await browser.GetStringAsync(response.Headers.Location);
        Assert.Contains("Choose a valid booking from the review queue.", queue);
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

    [Theory]
    [InlineData("Approved", "Current status is Approved.")]
    [InlineData("Rejected", "Current status is Rejected.")]
    [InlineData("Expired", "Current status is Expired.")]
    [InlineData(null, "Check booking #1 status")]
    public async Task ReviewFeedbackShowsCurrentStatusOrOffersALookup(string? currentStatus, string expectedFeedback)
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddHttpClient("BookingApi")
                .ConfigurePrimaryHttpMessageHandler(() => new ReviewFailureHandler(api.Server.CreateHandler(), currentStatus))));
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[2]);
        var token = await AuthenticatedMvc.GetAntiforgeryTokenAsync(browser, "/Account/Admin");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        });

        using var response = await browser.PostAsync("/AdminBookings/Approve/1", form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        using var queue = await browser.GetAsync(response.Headers.Location);
        Assert.Equal(currentStatus is null ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, queue.StatusCode);
        var html = await queue.Content.ReadAsStringAsync();
        Assert.Contains(expectedFeedback, html);
        if (currentStatus is null)
        {
            Assert.Contains("/AdminBookings/Status/1", html);
            Assert.Contains("?checkBookingId=1", html);
            var recoveredQueue = await browser.GetStringAsync(response.Headers.Location);
            Assert.Contains("/AdminBookings/Status/1", recoveredQueue);
        }
    }

    private sealed class ReviewFailureHandler(HttpMessageHandler inner, string? currentStatus) : DelegatingHandler(inner)
    {
        private bool queueHasFailed;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (currentStatus is null && !queueHasFailed && request.Method == HttpMethod.Get &&
                request.RequestUri?.AbsolutePath == "/api/admin/bookings")
            {
                queueHasFailed = true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath != "/api/admin/bookings/1/approve")
            {
                return base.SendAsync(request, cancellationToken);
            }

            return Task.FromResult(currentStatus is null
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = JsonContent.Create(new
                    {
                        title = "This booking is no longer eligible for review.",
                        currentStatus
                    })
                });
        }
    }
}
