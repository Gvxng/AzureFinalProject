using System.Globalization;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Services;

// Free and busy times of a resource for one Toronto day, using the same rules as booking creation.
public sealed class ResourceAvailabilityService(BookingDbContext database, TimeProvider clock)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly TimeOnly Opening = new(8, 0);
    private static readonly TimeOnly Closing = new(20, 0);
    private static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(30);

    // Returns null when the resource is unknown or retired.
    public async Task<AvailabilityResponse?> GetAsync(int resourceId, DateOnly date, CancellationToken cancellationToken)
    {
        if (!await database.Resources.AnyAsync(resource => resource.Id == resourceId && !resource.IsRetired, cancellationToken))
        {
            return null;
        }

        var approved = await GetApprovedAsync([resourceId], date, cancellationToken);
        return Compute(resourceId, date, approved[resourceId], clock.GetUtcNow());
    }

    // Keeps the resources that still have a free window of at least 30 minutes on the date.
    public async Task<List<ResourceSummary>> FilterAvailableAsync(
        List<ResourceSummary> resources, DateOnly date, CancellationToken cancellationToken)
    {
        var approved = await GetApprovedAsync(resources.Select(resource => resource.Id).ToList(), date, cancellationToken);
        var now = clock.GetUtcNow();
        return resources.Where(resource => Compute(resource.Id, date, approved[resource.Id], now).Free.Count > 0).ToList();
    }

    // Only Approved bookings occupy time. Pending, Rejected, and Cancelled bookings leave the time free.
    private async Task<ILookup<int, (DateTimeOffset Start, DateTimeOffset End)>> GetApprovedAsync(
        List<int> resourceIds, DateOnly date, CancellationToken cancellationToken)
    {
        var (openUtc, closeUtc) = (ToUtc(date, Opening), ToUtc(date, Closing));
        var bookings = await database.Bookings.AsNoTracking()
            .Where(booking => resourceIds.Contains(booking.ResourceId) && booking.Status == BookingStatus.Approved
                && booking.StartUtc < closeUtc && booking.EndUtc > openUtc)
            .Select(booking => new { booking.ResourceId, booking.StartUtc, booking.EndUtc })
            .ToListAsync(cancellationToken);
        return bookings.ToLookup(booking => booking.ResourceId, booking => (booking.StartUtc, booking.EndUtc));
    }

    public static AvailabilityResponse Compute(
        int resourceId, DateOnly date, IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> approved, DateTimeOffset now)
    {
        var (openUtc, closeUtc) = (ToUtc(date, Opening), ToUtc(date, Closing));

        // Busy: approved bookings inside campus hours. Overlapping or back-to-back bookings form one interval.
        var busy = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        foreach (var (start, end) in approved
            .Select(booking => (Start: Max(booking.Start, openUtc), End: Min(booking.End, closeUtc)))
            .Where(booking => booking.Start < booking.End)
            .OrderBy(booking => booking.Start))
        {
            if (busy.Count > 0 && start <= busy[^1].End)
            {
                busy[^1] = (busy[^1].Start, Max(busy[^1].End, end));
            }
            else
            {
                busy.Add((start, end));
            }
        }

        // Free: gaps of at least 30 minutes that start in the future. Bookings use whole minutes,
        // so the earliest start is the next minute after now.
        var nextMinute = new DateTimeOffset(now.UtcTicks - now.UtcTicks % TimeSpan.TicksPerMinute, TimeSpan.Zero)
            .AddMinutes(1);
        var cursor = Max(openUtc, nextMinute);
        var free = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        foreach (var (start, end) in busy.Append((closeUtc, closeUtc)))
        {
            if (start - cursor >= MinimumDuration)
            {
                free.Add((cursor, start));
            }

            cursor = Max(cursor, end);
        }

        return new AvailabilityResponse(resourceId, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            free.ConvertAll(ToTorontoInterval), busy.ConvertAll(ToTorontoInterval));
    }

    private static DateTimeOffset ToUtc(DateOnly date, TimeOnly time) =>
        new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time), Toronto), TimeSpan.Zero);

    private static TimeInterval ToTorontoInterval((DateTimeOffset Start, DateTimeOffset End) interval) =>
        new(ToTorontoTime(interval.Start), ToTorontoTime(interval.End));

    private static string ToTorontoTime(DateTimeOffset utc) =>
        TimeZoneInfo.ConvertTime(utc, Toronto).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static DateTimeOffset Max(DateTimeOffset first, DateTimeOffset second) => first > second ? first : second;

    private static DateTimeOffset Min(DateTimeOffset first, DateTimeOffset second) => first < second ? first : second;
}
