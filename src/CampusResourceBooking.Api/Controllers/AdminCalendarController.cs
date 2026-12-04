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
    // GET /api/admin/calendar?from=2026-12-07&to=2026-12-14
    [HttpGet]
    public async Task<ActionResult<List<BookingResponse>>> Get(
        [FromQuery] string? from, [FromQuery] string? to, CancellationToken cancellationToken)
    {
        var (range, errors) = CalendarDateRange.Parse(from, to);
        if (range is null)
        {
            return ValidationProblem(new ValidationProblemDetails(errors));
        }

        return await calendar.GetAsync(range, cancellationToken);
    }
}
