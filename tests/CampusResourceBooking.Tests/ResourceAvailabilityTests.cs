using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CampusResourceBooking.Tests;

// Booking creation at the reported boundaries runs against SQL Server in verify-compose-api.py.
public sealed class ResourceAvailabilityTests(AvailabilityApiFactory api) : IClassFixture<AvailabilityApiFactory>, IAsyncLifetime
{
    private const int MemberIndex = 0;
    private const string Day = "2030-05-06"; // A Monday in EDT (UTC-4).
    private static readonly DateOnly Date = new(2030, 5, 6);
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    async Task IAsyncLifetime.InitializeAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        if (await context.Bookings.AnyAsync(booking => booking.Id == 9201))
        {
            return; // The class fixture is shared, so seed the bookings only once.
        }

        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var owner = (await users.FindByEmailAsync(api.Accounts[MemberIndex].Email))!.Id;
        void Add(int id, int resourceId, int startHour, int startMinute, int endHour, int endMinute, BookingStatus status) =>
            context.Bookings.Add(new Booking
            {
                Id = id, ResourceId = resourceId, OwnerId = owner, Status = status,
                StartUtc = Local(Date, startHour, startMinute), EndUtc = Local(Date, endHour, endMinute)
            });

        Add(9201, 1, 8, 0, 19, 40, BookingStatus.Approved);   // Leaves 20 minutes: not available.
        Add(9202, 2, 8, 0, 19, 30, BookingStatus.Approved);   // Leaves exactly 30 minutes: available.
        Add(9203, 3, 8, 0, 20, 0, BookingStatus.Pending);     // Only Approved bookings occupy time.
        Add(9204, 3, 8, 0, 20, 0, BookingStatus.Rejected);
        Add(9205, 3, 8, 0, 20, 0, BookingStatus.Cancelled);
        Add(9206, 4, 9, 0, 9, 30, BookingStatus.Approved);    // Back-to-back approved bookings.
        Add(9207, 4, 9, 30, 10, 0, BookingStatus.Approved);
        (await context.Resources.SingleAsync(resource => resource.Id == 20)).IsRetired = true;
        await context.SaveChangesAsync();
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void BackToBackApprovedBookingsFormOneBusyInterval()
    {
        var result = Compute([(9, 0, 9, 30), (9, 30, 10, 0)], Date.AddDays(-1), 12);

        Assert.Equal(["09:00–10:00"], Format(result.Busy));
        Assert.Equal(["08:00–09:00", "10:00–20:00"], Format(result.Free));
    }

    [Fact]
    public void FreeWindowDoesNotUseAnOccupiedFractionOfAMinute()
    {
        var result = ResourceAvailabilityService.Compute(1, Date,
            [(Local(Date, 9, 0).AddSeconds(1), Local(Date, 9, 30).AddSeconds(1))], Local(Date, 7, 0));

        Assert.Equal(["09:00–09:31"], Format(result.Busy));
        Assert.Equal(["08:00–09:00", "09:31–20:00"], Format(result.Free));
    }

    [Fact]
    public async Task DetailsPageShowsTheSelectedDaysFreeAndBusyTimes()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[MemberIndex]);

        var html = await browser.GetStringAsync($"/Resources/Details/4?date={Day}");
        var full = await browser.GetStringAsync($"/Resources/Details/1?date={Day}");

        Assert.Contains($"Times for {Day} in Toronto time.", html);
        Assert.Matches("<ul id=\"free-times\">\\s*<li>08:00–09:00</li>\\s*<li>10:00–20:00</li>\\s*</ul>", html);
        Assert.Matches("<ul id=\"busy-times\">\\s*<li>09:00–10:00</li>\\s*</ul>", html);
        Assert.Contains($"value=\"{Day}\"", html);
        Assert.Contains($"href=\"/Bookings/Create/4?date={Day}\"", html);
        Assert.Contains("href=\"/Resources\">Back to the catalog", html);
        Assert.Contains($"value=\"{Day}\"", await browser.GetStringAsync($"/Bookings/Create/4?date={Day}"));
        Assert.Contains("No free window of at least 30 minutes remains on this date.", full);
    }

    [Fact]
    public async Task CatalogDateFilterListsOnlyAvailableResourcesAndKeepsTheDateInLinks()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[MemberIndex]);

        var html = await browser.GetStringAsync($"/Resources?date={Day}");
        var invalid = await browser.GetStringAsync("/Resources?date=2030-02-30");
        var past = await browser.GetStringAsync("/Resources?date=2020-01-06");

        Assert.Contains($"18 active resources found. Each has a free window of at least 30 minutes on {Day}", html);
        Assert.DoesNotContain($"/Resources/Details/1?date={Day}", html);
        Assert.Contains($"/Resources/Details/2?date={Day}", html);
        Assert.Contains("Enter a valid date as YYYY-MM-DD.", invalid);
        Assert.Contains("No active resources match your search with a free window of at least 30 minutes on 2020-01-06.", past);
    }

    private static AvailabilityResponse Compute(
        (int StartHour, int StartMinute, int EndHour, int EndMinute)[] approved, DateOnly today, int hour) =>
        ResourceAvailabilityService.Compute(1, Date,
            approved.Select(booking => (Local(Date, booking.StartHour, booking.StartMinute), Local(Date, booking.EndHour, booking.EndMinute))),
            new FrozenClock(Local(today, hour, 0)).GetUtcNow());

    private static List<string> Format(List<TimeInterval> intervals) =>
        intervals.ConvertAll(interval => $"{interval.StartTime}–{interval.EndTime}");

    private static DateTimeOffset Local(DateOnly date, int hour, int minute) =>
        new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(hour, minute)), Toronto), TimeSpan.Zero);

    private sealed class FrozenClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

public sealed class AvailabilityApiFactory : AuthApiFactory
{
    internal static TimeProvider Clock { get; } = new AvailabilityClock();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddScoped(provider =>
            new ResourceAvailabilityService(provider.GetRequiredService<BookingDbContext>(), Clock)));
    }

    private sealed class AvailabilityClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 5, 6, 3, 59, 59, TimeSpan.Zero);
    }
}
