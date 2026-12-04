using System.Globalization;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

[Authorize(Roles = "Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminCalendarController(BookingApiClient bookingApi, TimeProvider clock) : Controller
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly DateOnly EarliestWeek = new(2000, 1, 1);
    private static readonly DateOnly LatestWeek = new(2100, 12, 31);

    // GET /AdminCalendar?week=2026-12-09 shows Monday 2026-12-07 to Sunday 2026-12-13.
    [HttpGet]
    public async Task<IActionResult> Index(AdminCalendarViewModel model, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Toronto).DateTime);
        var selected = today;
        if (!string.IsNullOrWhiteSpace(model.Week))
        {
            if (DateOnly.TryParseExact(model.Week, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && day >= EarliestWeek && day <= LatestWeek)
            {
                selected = day;
            }
            else
            {
                // Keep the user's text in the field and show the current week underneath.
                ModelState.AddModelError(nameof(model.Week), "Enter a valid date between 2000-01-01 and 2100-12-31.");
            }
        }

        model.WeekStart = StartOfWeek(selected);
        var (status, bookings) = await bookingApi.GetCalendarAsync(model.WeekStart, model.WeekStart.AddDays(7), cancellationToken);
        if (bookings is null)
        {
            return await this.HandleApiFailureAsync(status);
        }

        model.Days = BuildDays(model.WeekStart, bookings);
        return View(model);
    }

    private static DateOnly StartOfWeek(DateOnly day) =>
        day.AddDays(-(((int)day.DayOfWeek + 6) % 7)); // Monday = 0 ... Sunday = 6

    // Convert each UTC booking to Toronto time and place it under its day, earliest first.
    private static List<CalendarDay> BuildDays(DateOnly weekStart, List<BookingSummary> bookings)
    {
        var local = bookings.Select(booking => new
        {
            booking,
            Start = TimeZoneInfo.ConvertTime(booking.StartUtc, Toronto),
            End = TimeZoneInfo.ConvertTime(booking.EndUtc, Toronto)
        }).ToList();

        return Enumerable.Range(0, 7).Select(offset =>
        {
            var date = weekStart.AddDays(offset);
            return new CalendarDay(date, local
                .Where(item => DateOnly.FromDateTime(item.Start.DateTime) == date)
                .OrderBy(item => item.Start).ThenBy(item => item.booking.Id)
                .Select(item => new CalendarBooking(item.booking.Id, item.booking.ResourceName,
                    TimeOnly.FromDateTime(item.Start.DateTime), TimeOnly.FromDateTime(item.End.DateTime), item.booking.Status))
                .ToList());
        }).ToList();
    }
}
