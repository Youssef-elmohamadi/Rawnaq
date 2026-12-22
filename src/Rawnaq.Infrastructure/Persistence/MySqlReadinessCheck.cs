using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Rawnaq.Infrastructure.Persistence;

internal sealed class MySqlReadinessCheck(IServiceScopeFactory scopeFactory, IHostEnvironment environment) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetService<RawnaqDbContext>();

        if (database is null || string.IsNullOrWhiteSpace(database.Database.GetConnectionString()))
            return HealthCheckResult.Unhealthy("MySQL is not configured.");

        if (!environment.IsStaging())
            return await database.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("MySQL is unavailable.");

        try
        {
            await database.Database.OpenConnectionAsync(cancellationToken);
            await using var versionCheck = database.Database.GetDbConnection().CreateCommand();
            versionCheck.CommandText = "SELECT VERSION()";
            if (await versionCheck.ExecuteScalarAsync(cancellationToken) is not string version ||
                !DatabaseProvider.MatchesVersion(version, DatabaseProvider.For(database)))
                return HealthCheckResult.Unhealthy("Rawnaq STG-DB-ENGINE: check the configured provider and server series.");

            var applied = await database.Database.GetAppliedMigrationsAsync(cancellationToken);
            return database.Database.GetMigrations().SequenceEqual(applied)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Rawnaq STG-DB-HISTORY: check the deployed migration history and run the approved initializer if needed.");
        }
        catch (DbException)
        {
            return HealthCheckResult.Unhealthy("Rawnaq STG-DB-CONNECTION: check TLS, database reachability and runtime account privileges.");
        }
    }
}
