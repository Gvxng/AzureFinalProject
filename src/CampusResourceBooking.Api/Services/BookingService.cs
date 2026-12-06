using System.Data;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Services;

public sealed class BookingService(BookingDbContext database, TimeProvider clock)
{
    public async Task<BookingCreation> CreateAsync(
        string ownerId, int resourceId, BookingWindow window, CancellationToken cancellationToken)
    {
        try
        {
            // Keep the lock, current state reads, and insert on the same transaction.
            await using var transaction = await database.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            if (!await ResourceWriteLock.TryAcquireAsync(transaction, resourceId, cancellationToken))
            {
                return new(BookingCreationStatus.Retry);
            }

            var now = clock.GetUtcNow();
            if (window.StartUtc <= now)
            {
                return new(BookingCreationStatus.PastStart);
            }

            var resource = await database.Resources.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == resourceId, cancellationToken);
            if (resource is null)
            {
                return new(BookingCreationStatus.ResourceNotFound);
            }

            if (resource.IsRetired)
            {
                return new(BookingCreationStatus.ResourceRetired);
            }

            var bookings = database.Bookings.Where(booking => booking.ResourceId == resourceId);
            if (await bookings.AnyAsync(window.ApprovedOverlap(), cancellationToken))
            {
                return new(BookingCreationStatus.Overlap);
            }

            var existingId = await bookings
                .Where(booking => booking.OwnerId == ownerId && booking.Status == BookingStatus.Pending
                    && booking.StartUtc == window.StartUtc && booking.EndUtc == window.EndUtc)
                .Select(booking => (int?)booking.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (existingId.HasValue)
            {
                return new(BookingCreationStatus.Duplicate, ExistingBookingId: existingId);
            }

            var created = new Booking
            {
                OwnerId = ownerId,
                ResourceId = resourceId,
                StartUtc = window.StartUtc,
                EndUtc = window.EndUtc,
                Status = BookingStatus.Pending
            };
            database.Bookings.Add(created);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(BookingCreationStatus.Created, ToResponse(
                created.Id, resourceId, resource.Name, created.StartUtc, created.EndUtc, created.Status, now));
        }
        catch (Exception error) when (SqlServerErrors.IsLockFailure(error))
        {
            return new(BookingCreationStatus.Retry);
        }
    }

    public async Task<List<BookingResponse>> GetMineAsync(string ownerId, CancellationToken cancellationToken)
    {
        var bookings = await database.Bookings.AsNoTracking()
            .Where(booking => booking.OwnerId == ownerId)
            .OrderByDescending(booking => booking.StartUtc)
            .ThenByDescending(booking => booking.Id)
            .Select(booking => new
            {
                booking.Id,
                booking.ResourceId,
                ResourceName = booking.Resource.Name,
                booking.StartUtc,
                booking.EndUtc,
                booking.Status
            })
            .ToListAsync(cancellationToken);

        var now = clock.GetUtcNow();
        return bookings.ConvertAll(booking => ToResponse(
            booking.Id, booking.ResourceId, booking.ResourceName, booking.StartUtc, booking.EndUtc, booking.Status, now));
    }

    public async Task<BookingCancellationResult> CancelAsync(
        int id, string ownerId, CancellationToken cancellationToken)
    {
        try
        {
            // The owner and resource of a booking never change, so check them before taking the lock.
            var target = await database.Bookings.AsNoTracking()
                .Where(booking => booking.Id == id)
                .Select(booking => new { booking.ResourceId, booking.OwnerId })
                .SingleOrDefaultAsync(cancellationToken);
            if (target is null)
            {
                return new(BookingCancellationStatus.NotFound);
            }

            if (target.OwnerId != ownerId)
            {
                return new(BookingCancellationStatus.Forbidden);
            }

            await using var transaction = await database.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            if (!await ResourceWriteLock.TryAcquireAsync(transaction, target.ResourceId, cancellationToken))
            {
                return new(BookingCancellationStatus.Retry);
            }

            // Re-read the booking and the clock after the lock, because an Admin may have just decided it.
            var booking = await database.Bookings.SingleAsync(candidate => candidate.Id == id, cancellationToken);
            var now = clock.GetUtcNow();
            if (!Booking.CanBeCancelledAt(booking.Status, booking.StartUtc, now))
            {
                return new(BookingCancellationStatus.Ineligible,
                    Booking.EffectiveStatusAt(booking.Status, booking.StartUtc, now));
            }

            booking.Status = BookingStatus.Cancelled;
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(BookingCancellationStatus.Cancelled, booking.Status.ToString());
        }
        catch (Exception error) when (SqlServerErrors.IsLockFailure(error))
        {
            return new(BookingCancellationStatus.Retry);
        }
    }

    private static BookingResponse ToResponse(
        int id, int resourceId, string resourceName, DateTimeOffset startUtc, DateTimeOffset endUtc,
        BookingStatus status, DateTimeOffset now) =>
        new(id, resourceId, resourceName, startUtc.UtcDateTime, endUtc.UtcDateTime,
            Booking.EffectiveStatusAt(status, startUtc, now))
        {
            OwnerAction = Booking.OwnerActionAt(status, startUtc, now)
        };
}

public sealed record BookingCreation(
    BookingCreationStatus Status, BookingResponse? Booking = null, int? ExistingBookingId = null);

public sealed record BookingCancellationResult(BookingCancellationStatus Status, string? CurrentStatus = null);

public enum BookingCancellationStatus
{
    Cancelled,
    NotFound,
    Forbidden,
    Ineligible,
    Retry
}

public enum BookingCreationStatus
{
    Created,
    ResourceNotFound,
    ResourceRetired,
    PastStart,
    Duplicate,
    Overlap,
    Retry
}
