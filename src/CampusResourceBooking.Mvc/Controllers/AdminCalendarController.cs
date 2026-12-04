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

    // GET /AdminCalendar?week=2026-12-09 shows Monday 2026-12-07 to Sunday 2026-12-13.
    [HttpGet]
    public async Task<IActionResult> Index(AdminCalendarViewModel model, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Toronto).DateTime);
        model.ShowWeek((ModelState.IsValid ? model.SelectedDate : null) ?? today);
        var (status, bookings) = await bookingApi.GetCalendarAsync(model.WeekStart, model.NextWeek, cancellationToken);
        if (bookings is null)
        {
            return await this.HandleApiFailureAsync(status);
        }

        model.Days = BuildDays(model.WeekStart, model.DayCount, bookings);
        return View(model);
    }

    // Convert each UTC booking to Toronto time and place it under its day, earliest first.
    private static List<CalendarDay> BuildDays(DateOnly weekStart, int dayCount, List<BookingSummary> bookings)
    {
        var local = bookings.Select(booking => new
        {
            booking,
            Start = TimeZoneInfo.ConvertTime(booking.StartUtc, Toronto),
            End = TimeZoneInfo.ConvertTime(booking.EndUtc, Toronto)
        }).ToList();

        return Enumerable.Range(0, dayCount).Select(offset =>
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
