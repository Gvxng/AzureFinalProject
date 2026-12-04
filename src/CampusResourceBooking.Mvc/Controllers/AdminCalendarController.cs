using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

[Authorize(Roles = "Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminCalendarController(BookingApiClient bookingApi, TimeProvider clock) : Controller
{
    // GET /AdminCalendar?week=2026-12-09 shows Monday 2026-12-07 to Sunday 2026-12-13.
    [HttpGet]
    public async Task<IActionResult> Index(AdminCalendarViewModel model, CancellationToken cancellationToken)
    {
        model.ShowWeek(ModelState.IsValid ? model.SelectedDate : null, clock.GetUtcNow());
        var (status, bookings) = await bookingApi.GetCalendarAsync(model.WeekStart, model.NextWeek, cancellationToken);
        if (bookings is null)
        {
            return await this.HandleApiFailureAsync(status);
        }

        model.SetBookings(bookings);
        return View(model);
    }
}
