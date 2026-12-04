using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class AdminCalendarTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>, IAsyncLifetime
{
    private const int MemberIndex = 0;
    private const int AdminIndex = 2;

    // Week of Monday 2030-03-04. Toronto switches from EST (UTC-5) to EDT (UTC-4) on Sunday 2030-03-10.
    private const string WeekPath = "/api/admin/calendar?from=2030-03-04&to=2030-03-11";

    private static readonly (int Id, int ResourceId, string StartUtc, string EndUtc, BookingStatus Status)[] Fixtures =
    [
        (9001, 10, "2030-03-04T13:00:00Z", "2030-03-04T13:30:00Z", BookingStatus.Approved),  // Mon 08:00 EST
        (9002, 1, "2030-03-06T15:00:00Z", "2030-03-06T16:00:00Z", BookingStatus.Pending),    // Wed 10:00 EST
        (9003, 20, "2030-03-07T19:00:00Z", "2030-03-07T19:30:00Z", BookingStatus.Rejected),  // Thu 14:00, retired resource
        (9004, 2, "2030-03-08T17:00:00Z", "2030-03-08T17:30:00Z", BookingStatus.Cancelled),  // Fri 12:00 EST
        (9005, 3, "2030-03-10T13:00:00Z", "2030-03-10T13:30:00Z", BookingStatus.Approved),   // Sun 09:00 EDT
        (9006, 4, "2030-03-04T00:30:00Z", "2030-03-04T01:00:00Z", BookingStatus.Approved),   // Sun 03-03 19:30 EST: previous week
        (9007, 5, "2030-03-11T12:00:00Z", "2030-03-11T12:30:00Z", BookingStatus.Approved),   // Mon 03-11 08:00 EDT: next week
        (9008, 6, "2020-06-02T13:00:00Z", "2020-06-02T13:30:00Z", BookingStatus.Pending)     // Past Pending: Expired
    ];

    async Task IAsyncLifetime.InitializeAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        if (await context.Bookings.AnyAsync(booking => booking.Id == Fixtures[0].Id))
        {
            return; // The class fixture is shared, so seed the bookings only once.
        }

        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var owner = await users.FindByEmailAsync(api.Accounts[MemberIndex].Email);
        foreach (var (id, resourceId, start, end, status) in Fixtures)
        {
            context.Bookings.Add(new Booking
            {
                Id = id, ResourceId = resourceId, OwnerId = owner!.Id, Status = status,
                StartUtc = DateTimeOffset.Parse(start, CultureInfo.InvariantCulture),
                EndUtc = DateTimeOffset.Parse(end, CultureInfo.InvariantCulture)
            });
        }

        (await context.Resources.SingleAsync(resource => resource.Id == 20)).IsRetired = true;
        await context.SaveChangesAsync();
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AdminGetsTheTorontoWeekInStartOrderIncludingRetiredResourceHistory()
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);

        var week = (await admin.GetFromJsonAsync<List<BookingResponse>>(WeekPath))!;

        Assert.Equal([9001, 9002, 9003, 9004, 9005], week.Select(booking => booking.Id));
        Assert.Equal(["Approved", "Pending", "Rejected", "Cancelled", "Approved"], week.Select(booking => booking.Status));
        Assert.Equal("Audiovisual Kit AV-02", week.Single(booking => booking.Id == 9003).ResourceName);
        var monday = week[0];
        Assert.Equal(new BookingResponse(9001, 10, "Study Room 2",
            new DateTime(2030, 3, 4, 13, 0, 0, DateTimeKind.Utc), new DateTime(2030, 3, 4, 13, 30, 0, DateTimeKind.Utc), "Approved"), monday);
    }

    [Fact]
    public async Task PendingBookingThatAlreadyStartedShowsAsExpired()
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);

        var week = await admin.GetFromJsonAsync<List<BookingResponse>>("/api/admin/calendar?from=2020-06-01&to=2020-06-08");

        Assert.Equal("Expired", Assert.Single(week!).Status);
    }

    [Fact]
    public async Task EmptyWeekReturnsAnEmptyArray()
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);

        using var response = await admin.GetAsync("/api/admin/calendar?from=2031-01-06&to=2031-01-13");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task MemberReceivesForbiddenAndAnonymousReceivesUnauthorized()
    {
        using var member = await api.CreateSignedInClientAsync(MemberIndex);
        using var anonymous = api.CreateClient();

        using var forbidden = await member.GetAsync(WeekPath);
        using var unauthorized = await anonymous.GetAsync(WeekPath);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        foreach (var response in new[] { forbidden, unauthorized })
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Theory]
    [InlineData("?to=2030-03-11", "from")]
    [InlineData("?from=2030-03-04", "to")]
    [InlineData("?from=2030-3-4&to=2030-03-11", "from")]
    [InlineData("?from=2030-03-04&to=next-week", "to")]
    [InlineData("?from=2030-03-11&to=2030-03-04", "to")]
    [InlineData("?from=2030-03-04&to=2030-03-04", "to")]
    [InlineData("?from=2030-03-01&to=2030-04-02", "to")]
    public async Task InvalidRangeReturnsValidationProblem(string query, string expectedField)
    {
        using var admin = await api.CreateSignedInClientAsync(AdminIndex);

        using var response = await admin.GetAsync("/api/admin/calendar" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(expectedField, Assert.Single(problem!.Errors).Key);
    }

    [Fact]
    public async Task CalendarPageShowsTorontoTimesResourcesAndHighlightsReservations()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[AdminIndex]);

        // Any date in the week selects that Monday-to-Sunday week.
        var html = await browser.GetStringAsync("/AdminCalendar?week=2030-03-07");

        Assert.Contains("Week of 2030-03-04 to 2030-03-10, Toronto time.", html);
        Assert.Contains("5 booking(s) in this week.", html);
        AssertRow(html, 9001, "booking-reserved", "08:00–08:30", "Study Room 2", "Approved \\(Reserved\\)");
        AssertRow(html, 9002, "booking-other", "10:00–11:00", "Classroom A-101", "Pending");
        AssertRow(html, 9003, "booking-other", "14:00–14:30", "Audiovisual Kit AV-02", "Rejected");
        AssertRow(html, 9004, "booking-other", "12:00–12:30", "Classroom A-102", "Cancelled");
        AssertRow(html, 9005, "booking-reserved", "09:00–09:30", "Classroom A-201", "Approved \\(Reserved\\)");
        Assert.Contains("Monday 2030-03-04", html);
        Assert.Contains("Sunday 2030-03-10", html);
        Assert.DoesNotContain("booking-9006", html);
        Assert.DoesNotContain("booking-9007", html);
        Assert.Contains("/AdminCalendar?week=2030-02-25", html);
        Assert.Contains("/AdminCalendar?week=2030-03-11", html);
    }

    [Fact]
    public async Task CalendarPageShowsAnEmptyWeekMessage()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[AdminIndex]);

        var html = await browser.GetStringAsync("/AdminCalendar?week=2031-01-08");

        Assert.Contains("Week of 2031-01-06 to 2031-01-12, Toronto time.", html);
        Assert.Contains("No bookings in this week.", html);
    }

    [Fact]
    public async Task CalendarPageDefaultsToTheCurrentTorontoWeekAndValidatesTheDate()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[AdminIndex]);
        var toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, toronto).DateTime);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var current = await browser.GetStringAsync("/AdminCalendar");
        using var invalid = await browser.GetAsync("/AdminCalendar?week=not-a-date");
        var invalidHtml = await invalid.Content.ReadAsStringAsync();

        Assert.Contains($"Week of {monday} to", current);
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("Enter a valid date between 2000-01-01 and 2100-12-31.", invalidHtml);
        Assert.Contains("value=\"not-a-date\"", invalidHtml);
        Assert.Contains($"Week of {monday} to", invalidHtml);
    }

    [Fact]
    public async Task MemberCannotOpenTheCalendarPage()
    {
        using var mvc = AuthenticatedMvc.CreateFactory(api);
        using var browser = AuthenticatedMvc.CreateBrowser(mvc);
        await AuthenticatedMvc.SignInAsync(browser, api.Accounts[MemberIndex]);

        using var response = await browser.GetAsync("/AdminCalendar?week=2030-03-04");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
        Assert.DoesNotContain("Weekly calendar", await browser.GetStringAsync("/Resources"));
    }

    private static void AssertRow(string html, int id, string cssClass, string time, string resource, string status) =>
        Assert.Matches($"<tr id=\"booking-{id}\" class=\"{cssClass}\">\\s*<td>{time}</td>\\s*<td>{resource}</td>\\s*<td>{status}</td>", html);
}
