using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Services;

// Reads the Admin calendar: every booking whose interval intersects a Toronto date range.
public sealed class BookingCalendarService(BookingDbContext database, TimeProvider clock)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // from is inclusive and to is exclusive. A null end includes the last supported date.
    public async Task<List<BookingResponse>> GetAsync(DateOnly from, DateOnly? to, CancellationToken cancellationToken)
    {
        var fromUtc = StartOfTorontoDayUtc(from);
        var toUtc = to is { } end ? StartOfTorontoDayUtc(end) : DateTimeOffset.MaxValue;
        var now = clock.GetUtcNow();

        // Start-inclusive, end-exclusive intervals: a booking ending exactly at "from" is not in the range.
        // Retired resources are not filtered out, so their booking history stays visible.
        return await database.Bookings.AsNoTracking()
            .Where(booking => booking.StartUtc < toUtc && booking.EndUtc > fromUtc)
            .OrderBy(booking => booking.StartUtc).ThenBy(booking => booking.Id)
            .Select(booking => new BookingResponse(booking.Id, booking.ResourceId, booking.Resource.Name,
                booking.StartUtc.UtcDateTime, booking.EndUtc.UtcDateTime,
                Booking.EffectiveStatusAt(booking.Status, booking.StartUtc, now)))
            .ToListAsync(cancellationToken);
    }

    private static DateTimeOffset StartOfTorontoDayUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        // Some historical Toronto clock changes skipped midnight.
        while (Toronto.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        if (Toronto.IsAmbiguousTime(local))
        {
            return new DateTimeOffset(local, Toronto.GetAmbiguousTimeOffsets(local).Max()).ToUniversalTime();
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, Toronto);
    }
}
