using Microsoft.EntityFrameworkCore.Storage;

namespace CampusResourceBooking.Api.Data;

internal static class ResourceWriteLock
{
    public static Task<bool> TryAcquireAsync(
        IDbContextTransaction transaction, int resourceId, CancellationToken cancellationToken) =>
        SqlApplicationLock.TryAcquireAsync(transaction,
            FormattableString.Invariant($"CampusResourceBooking:Resource:{resourceId}"), 3000, cancellationToken);
}
