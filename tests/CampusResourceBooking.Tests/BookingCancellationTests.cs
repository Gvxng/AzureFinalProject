using System.Net;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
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
    public void PendingBookingCanBeWithdrawnUntilItsExactStart(long ticksFromStart, bool expected, string status)
    {
        var start = new DateTimeOffset(2030, 3, 6, 15, 0, 0, TimeSpan.Zero);
        var now = new FrozenClock(start.AddTicks(ticksFromStart)).GetUtcNow();

        Assert.Equal(expected, Booking.CanBeCancelledAt(BookingStatus.Pending, start, now));
        Assert.Equal(status, Booking.EffectiveStatusAt(BookingStatus.Pending, start, now));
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
