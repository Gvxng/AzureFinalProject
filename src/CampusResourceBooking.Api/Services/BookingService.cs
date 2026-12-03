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
            var existingId = await bookings
                .Where(booking => booking.OwnerId == ownerId && booking.Status == BookingStatus.Pending
                    && booking.StartUtc == window.StartUtc && booking.EndUtc == window.EndUtc)
                .Select(booking => (int?)booking.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (existingId.HasValue)
            {
                return new(BookingCreationStatus.Duplicate, ExistingBookingId: existingId);
            }

            if (await bookings.AnyAsync(booking => booking.Status == BookingStatus.Approved
                && booking.StartUtc < window.EndUtc && window.StartUtc < booking.EndUtc, cancellationToken))
            {
                return new(BookingCreationStatus.Overlap);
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

    private static BookingResponse ToResponse(
        int id, int resourceId, string resourceName, DateTimeOffset startUtc, DateTimeOffset endUtc,
        BookingStatus status, DateTimeOffset now) =>
        new(id, resourceId, resourceName, startUtc.UtcDateTime, endUtc.UtcDateTime,
            status == BookingStatus.Pending && startUtc <= now ? "Expired" : status.ToString());
}

public sealed record BookingCreation(
    BookingCreationStatus Status, BookingResponse? Booking = null, int? ExistingBookingId = null);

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
