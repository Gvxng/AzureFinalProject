using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CampusResourceBooking.Api.Data;

public sealed class DatabaseReadinessCheck(BookingDbContext database) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var pendingMigrations = await database.Database.GetPendingMigrationsAsync(cancellationToken);
        if (pendingMigrations.Any())
        {
            return HealthCheckResult.Unhealthy("Booking database migrations are pending.");
        }

        var hasCategories = await database.ResourceCategories.AnyAsync(cancellationToken);
        return hasCategories
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The resource category seed is missing.");
    }
}
