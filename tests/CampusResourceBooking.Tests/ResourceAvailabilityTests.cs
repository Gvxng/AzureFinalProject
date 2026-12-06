using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using MvcResourcesController = CampusResourceBooking.Mvc.Controllers.ResourcesController;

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
    public void EmptyDayIsFreeDuringCampusHours()
    {
        var result = Compute([], Date.AddDays(-1), 12);

        Assert.Equal(["08:00–20:00"], Format(result.Free));
        Assert.Empty(result.Busy);
    }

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

    [Theory]
    [InlineData(30, new[] { "12:00–12:30" })]
    [InlineData(29, new string[0])]
    public void GapMustLastAtLeast30Minutes(int gapMinutes, string[] expectedFree)
    {
        var result = Compute([(8, 0, 12, 0), (12, gapMinutes, 20, 0)], Date.AddDays(-1), 12);

        Assert.Equal(expectedFree, Format(result.Free));
    }

    [Theory]
    [InlineData(10, 17, 30, new[] { "10:18–20:00" })]  // Partly elapsed day: the next whole minute.
    [InlineData(10, 17, 0, new[] { "10:18–20:00" })]   // A start must be after now, not equal to it.
    [InlineData(7, 59, 59, new[] { "08:00–20:00" })]
    [InlineData(19, 29, 59, new[] { "19:30–20:00" })]  // Exactly 30 minutes remain.
    [InlineData(19, 30, 0, new string[0])]             // 19:31–20:00 is too short.
    public void PartlyElapsedDayStartsAtTheNextMinute(int hour, int minute, int second, string[] expectedFree)
    {
        var now = Local(Date, hour, minute).AddSeconds(second);

        var result = ResourceAvailabilityService.Compute(1, Date, [], new FrozenClock(now).GetUtcNow());

        Assert.Equal(expectedFree, Format(result.Free));
    }

    [Fact]
    public void PastDayHasNoFreeTimeButKeepsItsBusyTime()
    {
        var result = Compute([(9, 0, 9, 30)], Date.AddDays(1), 12);

        Assert.Empty(result.Free);
        Assert.Equal(["09:00–09:30"], Format(result.Busy));
    }

    [Theory]
    [InlineData("2030-03-10")] // Toronto switches to EDT at 02:00.
    [InlineData("2030-11-03")] // Toronto switches back to EST at 02:00.
    public void DaylightSavingDaysKeepTorontoCampusHours(string day)
    {
        var date = DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        var result = ResourceAvailabilityService.Compute(1, date, [(Local(date, 9, 0), Local(date, 9, 30))],
            Local(date.AddDays(-1), 12, 0));

        Assert.Equal(["08:00–09:00", "09:30–20:00"], Format(result.Free));
    }

    [Fact]
    public async Task DateFilterKeepsResourcesWithA30MinuteFreeWindow()
    {
        using var member = await api.CreateSignedInClientAsync(MemberIndex);

        var all = (await member.GetFromJsonAsync<List<ResourceSummary>>($"/api/resources?date={Day}"))!;
        var classrooms = (await member.GetFromJsonAsync<List<ResourceSummary>>($"/api/resources?date={Day}&category=1"))!;
        var past = (await member.GetFromJsonAsync<List<ResourceSummary>>("/api/resources?date=2020-01-06"))!;

        var ids = all.Select(resource => resource.Id).ToList();
        Assert.Equal(18, ids.Count); // 19 active resources minus resource 1.
        Assert.DoesNotContain(1, ids);
        Assert.Contains(2, ids);
        Assert.Contains(3, ids);
        Assert.Contains(4, ids);
        Assert.DoesNotContain(1, classrooms.Select(resource => resource.Id));
        Assert.All(classrooms, resource => Assert.Equal(1, resource.Category.Id));
        Assert.Empty(past);
    }

    [Theory]
    [InlineData(1, new string[0], new[] { "08:00–19:40" })]
    [InlineData(2, new[] { "19:30–20:00" }, new[] { "08:00–19:30" })]
    [InlineData(3, new[] { "08:00–20:00" }, new string[0])]
    [InlineData(4, new[] { "08:00–09:00", "10:00–20:00" }, new[] { "09:00–10:00" })]
    public async Task AvailabilityReturnsFreeAndBusyTorontoTimes(int resourceId, string[] free, string[] busy)
    {
        using var member = await api.CreateSignedInClientAsync(MemberIndex);

        var result = (await member.GetFromJsonAsync<AvailabilityResponse>(
            $"/api/resources/{resourceId}/availability?date={Day}"))!;

        Assert.Equal((resourceId, Day), (result.ResourceId, result.Date));
        Assert.Equal(free, Format(result.Free));
        Assert.Equal(busy, Format(result.Busy));
    }

    [Theory]
    [InlineData("/api/resources?date=2030-5-6")]
    [InlineData("/api/resources?date=")]
    [InlineData("/api/resources?date=%20")]
    [InlineData("/api/resources/2/availability")]
    [InlineData("/api/resources/2/availability?date=tomorrow")]
    [InlineData("/api/resources/2/availability?date=2100-02-29")]
    public async Task InvalidDateReturnsValidationProblem(string path)
    {
        using var member = await api.CreateSignedInClientAsync(MemberIndex);

        using var response = await member.GetAsync(path);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal("date", Assert.Single(problem!.Errors).Key);
    }

    [Theory]
    [InlineData("2101-01-01", "20:00")]
    [InlineData("9999-12-31", "18:59")]
    public async Task AvailabilityAcceptsDatesBookingCreationCanUse(string date, string end)
    {
        using var member = await api.CreateSignedInClientAsync(MemberIndex);
        var response = await member.GetFromJsonAsync<AvailabilityResponse>($"/api/resources/3/availability?date={date}");
        var window = Assert.Single(response!.Free);

        Assert.Equal(new TimeInterval("08:00", end), window);
        Assert.NotNull(BookingWindow.Validate(date, window.StartTime, window.EndTime, AvailabilityApiFactory.Clock.GetUtcNow()).Window);
        Assert.Contains(await member.GetFromJsonAsync<List<ResourceSummary>>($"/api/resources?date={date}") ?? [],
            resource => resource.Id == 3);
    }

    [Fact]
    public async Task UnknownOrRetiredResourceReturnsNotFoundAndAnonymousIsUnauthorized()
    {
        using var member = await api.CreateSignedInClientAsync(MemberIndex);
        using var anonymous = api.CreateClient();

        using var unknown = await member.GetAsync($"/api/resources/9999/availability?date={Day}");
        using var retired = await member.GetAsync($"/api/resources/20/availability?date={Day}");
        using var unauthorized = await anonymous.GetAsync($"/api/resources/2/availability?date={Day}");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, retired.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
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
        Assert.Contains($"value=\"{Day}\"", await browser.GetStringAsync($"/Bookings/Create/4?date={Day}"));
        Assert.Contains("No free window of at least 30 minutes remains on this date.", full);
    }

    [Fact]
    public async Task DetailsPageDefaultsToTodayAndValidatesTheDate()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api, services =>
        {
            services.AddControllersWithViews().AddControllersAsServices();
            services.AddTransient(provider => new MvcResourcesController(
                provider.GetRequiredService<BookingApiClient>(), AvailabilityApiFactory.Clock));
        });
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[MemberIndex]);
        const string today = "2030-05-05";

        var current = await browser.GetStringAsync("/Resources/Details/3");
        using var invalid = await browser.GetAsync("/Resources/Details/3?date=not-a-date");
        var invalidHtml = await invalid.Content.ReadAsStringAsync();

        Assert.Contains($"Times for {today} in Toronto time.", current);
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("Enter a valid date as YYYY-MM-DD.", invalidHtml);
        Assert.Contains($"Times for {today} in Toronto time.", invalidHtml);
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

        Assert.Contains($"18 active resource(s) found. Each has a free window of at least 30 minutes on {Day}", html);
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
