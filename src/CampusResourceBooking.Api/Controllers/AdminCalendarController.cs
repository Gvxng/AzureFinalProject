using System.Globalization;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api/admin/calendar")]
[Authorize(Roles = "Admin")]
public sealed class AdminCalendarController(BookingCalendarService calendar) : ControllerBase
{
    private const int MaximumDays = 31;
    private const string AfterLastDate = "10000-01-01";

    // GET /api/admin/calendar?from=2026-12-07&to=2026-12-14
    [HttpGet]
    public async Task<ActionResult<List<BookingResponse>>> Get(
        [FromQuery] string? from, [FromQuery] string? to, CancellationToken cancellationToken)
    {
        var fromDate = ParseDate(from, "from");
        var toDate = to == AfterLastDate ? null : ParseDate(to, "to");
        if (fromDate is DateOnly start && ModelState.IsValid)
        {
            var endDay = toDate?.DayNumber ?? DateOnly.MaxValue.DayNumber + 1;
            var rangeDays = endDay - start.DayNumber;
            if (rangeDays <= 0)
            {
                ModelState.AddModelError("to", "Choose a to date after the from date.");
            }
            else if (rangeDays > MaximumDays)
            {
                ModelState.AddModelError("to", $"Choose a range of at most {MaximumDays} days.");
            }
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        return await calendar.GetAsync(fromDate!.Value, toDate, cancellationToken);
    }

    // Dates use the contract's YYYY-MM-DD format and are Toronto calendar days.
    private DateOnly? ParseDate(string? value, string field)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        ModelState.AddModelError(field, $"Enter the {field} date as YYYY-MM-DD.");
        return null;
    }
}
