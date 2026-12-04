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
        return database.Bookings.AsNoTracking()
            .Where(booking => booking.Status == BookingStatus.Pending && booking.StartUtc > now)
            .OrderBy(booking => booking.StartUtc).ThenBy(booking => booking.Id)
            .Select(booking => new AdminBookingResponse(booking.Id, booking.ResourceId, booking.Resource.Name,
                booking.StartUtc.UtcDateTime, booking.EndUtc.UtcDateTime, "Pending", booking.OwnerId))
            .ToListAsync(cancellationToken);
    }

    public async Task<BookingReviewResult> ReviewAsync(
        int id, bool approve, CancellationToken cancellationToken)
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

            var booking = await database.Bookings.Include(candidate => candidate.Resource)
                .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
            if (booking is null)
            {
                return new(BookingReviewStatus.NotFound);
            }

            if (!booking.CanBeReviewedAt(clock.GetUtcNow()))
            {
                return new(BookingReviewStatus.Ineligible);
            }

            var window = new BookingWindow(booking.StartUtc, booking.EndUtc);
            if (approve && await database.Bookings.Where(candidate => candidate.ResourceId == resourceId)
                .AnyAsync(window.ApprovedOverlap(), cancellationToken))
            {
                return new(BookingReviewStatus.Overlap);
            }

            booking.Status = approve ? BookingStatus.Approved : BookingStatus.Rejected;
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
}

public sealed record BookingReviewResult(BookingReviewStatus Status, BookingResponse? Booking = null);

public enum BookingReviewStatus
{
    Reviewed,
    NotFound,
    Ineligible,
    Overlap,
    Retry
}
