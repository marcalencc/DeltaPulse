using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace DeltaPulse.Core.Storage;

public sealed class StoreHealthCheck(ISnapshotStore store) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await store.PingAsync().WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("The snapshot store can't be reached.", ex);
        }
    }
}
