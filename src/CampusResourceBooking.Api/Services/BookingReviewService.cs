using System.Data;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Services;

public sealed class BookingReviewService(BookingDbContext database, TimeProvider clock)
{
    public Task<List<AdminBookingResponse>> GetPendingAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var pending = database.Bookings.AsNoTracking()
            .Where(Booking.ReviewableAt(now))
            .OrderBy(booking => booking.StartUtc).ThenBy(booking => booking.Id);
        return ToAdminResponses(pending, now).ToListAsync(cancellationToken);
    }

    public Task<AdminBookingResponse?> GetAsync(int id, CancellationToken cancellationToken) =>
        ToAdminResponses(database.Bookings.AsNoTracking().Where(booking => booking.Id == id), clock.GetUtcNow())
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<BookingReviewResult> ReviewAsync(
        int id, BookingDecision decision, CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            // Locate the resource without tracking booking state before the lock.
            var resourceId = await database.Bookings.Where(booking => booking.Id == id)
                .Select(booking => (int?)booking.ResourceId).SingleOrDefaultAsync(cancellationToken);
            if (resourceId is null)
            {
                return new(BookingReviewStatus.NotFound);
            }

            if (!await ResourceWriteLock.TryAcquireAsync(transaction, resourceId.Value, cancellationToken))
            {
                return new(BookingReviewStatus.Retry);
            }

            var now = clock.GetUtcNow();
            var booking = await database.Bookings.Include(candidate => candidate.Resource)
                .Where(Booking.ReviewableAt(now))
                .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
            if (booking is null)
            {
                var existing = await GetAsync(id, cancellationToken);
                return existing is null
                    ? new(BookingReviewStatus.NotFound)
                    : new(BookingReviewStatus.Ineligible, CurrentStatus: existing.Status);
            }

            if (decision == BookingDecision.Approve)
            {
                var window = new BookingWindow(booking.StartUtc, booking.EndUtc);
                if (await database.Bookings.Where(candidate => candidate.ResourceId == resourceId)
                    .AnyAsync(window.ApprovedOverlap(), cancellationToken))
                {
                    return new(BookingReviewStatus.Overlap, CurrentStatus: nameof(BookingStatus.Pending));
                }
            }

            booking.Status = decision == BookingDecision.Approve ? BookingStatus.Approved : BookingStatus.Rejected;
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(BookingReviewStatus.Reviewed, new BookingResponse(booking.Id, booking.ResourceId,
                booking.Resource.Name, booking.StartUtc.UtcDateTime, booking.EndUtc.UtcDateTime, booking.Status.ToString()));
        }
        catch (Exception error) when (SqlServerErrors.IsLockFailure(error))
        {
            return new(BookingReviewStatus.Retry);
        }
    }

    private static IQueryable<AdminBookingResponse> ToAdminResponses(IQueryable<Booking> bookings, DateTimeOffset now) =>
        bookings.Select(booking => new AdminBookingResponse(booking.Id, booking.ResourceId, booking.Resource.Name,
            booking.StartUtc.UtcDateTime, booking.EndUtc.UtcDateTime,
            Booking.EffectiveStatusAt(booking.Status, booking.StartUtc, now), booking.OwnerId));
}

public sealed record BookingReviewResult(
    BookingReviewStatus Status, BookingResponse? Booking = null, string? CurrentStatus = null);

public enum BookingDecision
{
    Approve,
    Reject
}

public enum BookingReviewStatus
{
    Reviewed,
    NotFound,
    Ineligible,
    Overlap,
    Retry
}
