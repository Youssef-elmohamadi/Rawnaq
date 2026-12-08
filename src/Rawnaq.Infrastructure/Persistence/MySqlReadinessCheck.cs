using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Rawnaq.Infrastructure.Persistence;

internal sealed class MySqlReadinessCheck(IServiceScopeFactory scopeFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetService<RawnaqDbContext>();

        if (database is null || string.IsNullOrWhiteSpace(database.Database.GetConnectionString()))
            return HealthCheckResult.Unhealthy("MySQL is not configured.");

        return await database.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("MySQL is unavailable.");
    }
}
