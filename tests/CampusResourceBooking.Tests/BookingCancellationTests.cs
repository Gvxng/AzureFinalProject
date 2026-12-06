using System.Net;
using System.Net.Http.Json;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CampusResourceBooking.Tests;

// The locked cancellation path and the races with approval run against SQL Server in verify-compose-api.py.
public sealed class BookingCancellationTests(CancellationApiFactory api) : IClassFixture<CancellationApiFactory>, IAsyncLifetime
{
    private const int OwnerIndex = 0;
    private const int OtherMemberIndex = 1;
    private const int AdminIndex = 2;
    private const int PendingId = 9101;
    private const int ApprovedId = 9102;
    private const int ClosingId = 9103;
    private const int RejectedId = 9104;
    private const int OtherOwnerId = 9105;

    async Task IAsyncLifetime.InitializeAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        if (await context.Bookings.AnyAsync(booking => booking.Id == PendingId))
        {
            return; // The class fixture is shared, so seed the bookings only once.
        }

        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var owner = (await users.FindByEmailAsync(api.Accounts[OwnerIndex].Email))!.Id;
        var otherMember = (await users.FindByEmailAsync(api.Accounts[OtherMemberIndex].Email))!.Id;
        var now = CancellationApiFactory.Clock.GetUtcNow();
        AddBooking(context, PendingId, 1, owner, now.AddDays(2), BookingStatus.Pending);
        AddBooking(context, ApprovedId, 2, owner, now.AddDays(2), BookingStatus.Approved);
        AddBooking(context, ClosingId, 3, owner, now.AddMinutes(30), BookingStatus.Approved);
        AddBooking(context, RejectedId, 4, owner, now.AddDays(2), BookingStatus.Rejected);
        AddBooking(context, OtherOwnerId, 5, otherMember, now.AddDays(2), BookingStatus.Pending);
        await context.SaveChangesAsync();
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(61, true)]
    public void ApprovedBookingCanBeCancelledUntil60MinutesBeforeTheStart(int minutesBeforeStart, bool expected)
    {
        var start = new DateTimeOffset(2030, 3, 6, 15, 0, 0, TimeSpan.Zero);
        var clock = new FrozenClock(start.AddMinutes(-minutesBeforeStart));

        Assert.Equal(expected, Booking.CanBeCancelledAt(BookingStatus.Approved, start, clock.GetUtcNow()));
    }

    [Theory]
    [InlineData(-1L, true, "Pending")]
    [InlineData(0L, false, "Expired")]
    [InlineData(1L, false, "Expired")]
    public void PendingBookingCanBeWithdrawnUntilItsExactStart(long ticksFromStart, bool expected, string status)
    {
        var start = new DateTimeOffset(2030, 3, 6, 15, 0, 0, TimeSpan.Zero);
        var now = new FrozenClock(start.AddTicks(ticksFromStart)).GetUtcNow();

        Assert.Equal(expected, Booking.CanBeCancelledAt(BookingStatus.Pending, start, now));
        Assert.Equal(status, Booking.EffectiveStatusAt(BookingStatus.Pending, start, now));
    }

    [Theory]
    [InlineData(BookingStatus.Rejected)]
    [InlineData(BookingStatus.Cancelled)]
    public void EndedBookingCannotBeCancelledAgain(BookingStatus status)
    {
        var start = new DateTimeOffset(2030, 3, 6, 15, 0, 0, TimeSpan.Zero);

        Assert.False(Booking.CanBeCancelledAt(status, start, start.AddDays(-7)));
    }

    [Theory]
    [InlineData(OtherMemberIndex)]
    [InlineData(AdminIndex)]
    public async Task AnotherUserReceivesForbiddenAndTheBookingIsUnchanged(int callerIndex)
    {
        using var caller = await api.CreateSignedInClientAsync(callerIndex);

        using var response = await caller.DeleteAsync($"/api/bookings/{PendingId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(BookingStatus.Pending, await GetStoredStatusAsync(PendingId));
    }

    [Fact]
    public async Task UnknownBookingReturnsNotFoundAndAnonymousCallerReceivesUnauthorized()
    {
        using var owner = await api.CreateSignedInClientAsync(OwnerIndex);
        using var anonymous = api.CreateClient();

        using var notFound = await owner.DeleteAsync("/api/bookings/2147483647");
        using var unauthorized = await anonymous.DeleteAsync($"/api/bookings/{PendingId}");

        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(BookingStatus.Pending, await GetStoredStatusAsync(PendingId));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("2147483648")]
    public async Task InvalidBookingIdReturnsValidationProblem(string id)
    {
        using var owner = await api.CreateSignedInClientAsync(OwnerIndex);

        using var response = await owner.DeleteAsync($"/api/bookings/{id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal("id", Assert.Single(problem!.Errors).Key);
    }

    [Fact]
    public async Task MyBookingsShowsOnlyTheActionsThatAreStillAllowed()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[OwnerIndex]);

        var html = await browser.GetStringAsync("/Bookings");

        Assert.Contains($"action=\"/Bookings/Cancel/{PendingId}\"", html);
        Assert.Contains($"aria-label=\"Withdraw request {PendingId}\"", html);
        Assert.Contains($"action=\"/Bookings/Cancel/{ApprovedId}\"", html);
        Assert.Contains($"aria-label=\"Cancel booking {ApprovedId}\"", html);
        Assert.DoesNotContain($"/Bookings/Cancel/{ClosingId}", html);
        Assert.Contains("The cancellation window is closed.", html);
        Assert.DoesNotContain($"/Bookings/Cancel/{RejectedId}", html);
        Assert.DoesNotContain($"booking-{OtherOwnerId}", html);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, null, null, "Booking #9102 is now Cancelled.")]
    [InlineData(HttpStatusCode.Conflict, "Approved bookings can be cancelled only until 60 minutes before the start.", "Approved",
        "Approved bookings can be cancelled only until 60 minutes before the start. Current status is Approved.")]
    [InlineData(HttpStatusCode.Conflict, "This request can no longer be withdrawn because its start time has passed.", "Expired",
        "This request can no longer be withdrawn because its start time has passed. Current status is Expired.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, null, null,
        "The booking service is temporarily unavailable. Check the status of booking #9102 below before trying again.")]
    public async Task CancelShowsTheOutcomeOnMyBookings(
        HttpStatusCode apiStatus, string? title, string? currentStatus, string expectedMessage)
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddHttpClient("BookingApi")
                .ConfigurePrimaryHttpMessageHandler(() =>
                    new CancelResponseHandler(api.Server.CreateHandler(), apiStatus, title, currentStatus))));
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[OwnerIndex]);

        using var response = await PostCancelAsync(browser, ApprovedId.ToString());

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Bookings", response.Headers.Location!.OriginalString);
        Assert.Contains(expectedMessage, await browser.GetStringAsync("/Bookings"));
    }

    [Fact]
    public async Task CancellingAnotherUsersBookingThroughMvcShowsAccessDenied()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[OwnerIndex]);

        using var response = await PostCancelAsync(browser, OtherOwnerId.ToString());

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
        Assert.Equal(BookingStatus.Pending, await GetStoredStatusAsync(OtherOwnerId));
    }

    [Fact]
    public async Task AnUnavailableHistoryShowsHowToCheckTheCurrentStatus()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api, services => services.AddHttpClient("BookingApi")
            .ConfigurePrimaryHttpMessageHandler(() => new CancelResponseHandler(
                api.Server.CreateHandler(), HttpStatusCode.ServiceUnavailable, null, null, historyUnavailable: true)));
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[OwnerIndex]);

        using var response = await PostCancelAsync(browser, ApprovedId.ToString());
        using var history = await browser.GetAsync(response.Headers.Location);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, history.StatusCode);
        var html = await history.Content.ReadAsStringAsync();
        Assert.Contains("Reload My Bookings to check the current status before retrying a booking action.", html);
        Assert.DoesNotContain("/Bookings/Cancel/", html);
    }

    [Fact]
    public async Task InvalidIdAndMissingAntiforgeryAreRejected()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[OwnerIndex]);

        using var invalid = await PostCancelAsync(browser, "0");
        using var withoutToken = await browser.PostAsync($"/Bookings/Cancel/{PendingId}", null);

        Assert.Equal(HttpStatusCode.Redirect, invalid.StatusCode);
        Assert.Contains("Choose a valid booking from My Bookings.", await browser.GetStringAsync("/Bookings"));
        Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        Assert.Equal(BookingStatus.Pending, await GetStoredStatusAsync(PendingId));
    }

    private static async Task<HttpResponseMessage> PostCancelAsync(HttpClient browser, string id)
    {
        var token = await AuthenticatedMvc.GetAntiforgeryTokenAsync(browser, "/Bookings");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        });
        return await browser.PostAsync($"/Bookings/Cancel/{id}", form);
    }

    private async Task<BookingStatus> GetStoredStatusAsync(int id)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        return await context.Bookings.Where(booking => booking.Id == id).Select(booking => booking.Status).SingleAsync();
    }

    private static void AddBooking(
        BookingDbContext context, int id, int resourceId, string ownerId, DateTimeOffset start, BookingStatus status) =>
        context.Bookings.Add(new Booking
        {
            Id = id, ResourceId = resourceId, OwnerId = ownerId, Status = status,
            StartUtc = start, EndUtc = start.AddMinutes(30)
        });

    private sealed class FrozenClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // Stands in for the API's DELETE answer. Other requests, such as My Bookings, reach the real API.
    private sealed class CancelResponseHandler(
        HttpMessageHandler inner, HttpStatusCode status, string? title, string? currentStatus,
        bool historyUnavailable = false) : DelegatingHandler(inner)
    {
        private bool cancellationSubmitted;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Delete)
            {
                if (historyUnavailable && cancellationSubmitted && request.RequestUri?.AbsolutePath == "/api/bookings/mine")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                }

                return base.SendAsync(request, cancellationToken);
            }

            cancellationSubmitted = true;
            var response = new HttpResponseMessage(status);
            if (status == HttpStatusCode.Conflict)
            {
                response.Content = JsonContent.Create(new { title, status = 409, currentStatus });
            }

            return Task.FromResult(response);
        }
    }
}

public sealed class CancellationApiFactory : AuthApiFactory
{
    internal static TimeProvider Clock { get; } = new CancellationClock();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddScoped(provider =>
            new BookingService(provider.GetRequiredService<BookingDbContext>(), Clock)));
    }

    private sealed class CancellationClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 3, 6, 14, 0, 0, TimeSpan.Zero);
    }
}
