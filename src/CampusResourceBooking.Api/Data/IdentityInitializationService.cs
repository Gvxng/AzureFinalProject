using Microsoft.Extensions.Options;

namespace CampusResourceBooking.Api.Data;

public sealed class IdentityInitializationService(
    IServiceScopeFactory scopes,
    IOptions<IdentitySeedOptions> options,
    ILogger<IdentityInitializationService> logger) : BackgroundService
{
    private volatile bool initialized;

    public bool IsStartupProvisioningPending => options.Value.RunAtStartup && !initialized;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (IsStartupProvisioningPending && !stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IdentityInitializer>().InitializeAsync();
                initialized = true;
                return;
            }
            catch (Exception error) when (SqlServerErrors.ContainsSqlException(error))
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
}
