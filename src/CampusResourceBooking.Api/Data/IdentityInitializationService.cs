using Microsoft.Data.SqlClient;

namespace CampusResourceBooking.Api.Data;

public sealed class IdentityInitializationService(
    IServiceScopeFactory scopes,
    ILogger<IdentityInitializationService> logger) : BackgroundService
{
    private volatile bool initialized;

    public bool IsInitialized => initialized;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IdentityInitializer>().InitializeAsync();
                initialized = true;
                return;
            }
            catch (Exception error) when (ContainsSqlException(error))
            {
                logger.LogWarning(error, "Identity initialization could not access SQL Server. Retrying in 5 seconds.");
            }
            catch (InvalidOperationException error)
            {
                logger.LogError(error, "Identity initialization failed. Correct the seed configuration or role assignments and restart the API.");
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private static bool ContainsSqlException(Exception error)
    {
        // EF Core can wrap a SQL connection failure in an InvalidOperationException.
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is SqlException)
            {
                return true;
            }
        }

        return false;
    }
}
