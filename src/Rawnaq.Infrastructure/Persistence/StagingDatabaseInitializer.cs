using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rawnaq.Infrastructure.Persistence;

public sealed class StagingDatabaseInitializer(RawnaqDbContext database)
{
    private const int ApprovedCount = 16;
    private const string ApprovedTarget = "20261222133345_ProviderAttemptMetering";

    public async Task<int> InitializeAsync(string expectedDatabase, CancellationToken cancellationToken = default)
    {
        var approved = database.Database.GetMigrations().Take(ApprovedCount).ToArray();
        if (approved.Length != ApprovedCount || approved[^1] != ApprovedTarget)
            throw new InvalidOperationException("The staging migration manifest does not match the approved release.");
        if (database.Database.HasPendingModelChanges())
            throw new InvalidOperationException("The configured provider model has changes outside the approved migration manifest.");

        await database.Database.OpenConnectionAsync(cancellationToken);
        var connection = database.Database.GetDbConnection();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(expectedDatabase.ToUpperInvariant())));
        var lockName = "rawnaq-init:" + hash[..48];
        var locked = false;
        try
        {
            if (await ScalarAsync(connection, "SELECT VERSION()", null, cancellationToken) is not string version ||
                !DatabaseProvider.MatchesVersion(version, DatabaseProvider.For(database)))
                throw new InvalidOperationException("The connected database version does not match the configured engine.");
            if (await ScalarAsync(connection, "SELECT DATABASE()", null, cancellationToken) is not string actual ||
                !string.Equals(actual, expectedDatabase, StringComparison.Ordinal))
                throw new InvalidOperationException("The connected database does not match the explicit target.");
            if (await ScalarAsync(connection, "SELECT @@default_storage_engine", null, cancellationToken) is not string engine ||
                !string.Equals(engine, "InnoDB", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Set the Staging database default storage engine to InnoDB before initialization.");

            var value = await ScalarAsync(connection, "SELECT GET_LOCK(@name, 10)", lockName, cancellationToken);
            locked = value is not null && value != DBNull.Value && Convert.ToInt32(value) == 1;
            if (!locked)
                throw new InvalidOperationException("A database initialization is already running or the server cannot acquire its lock.");

            var applied = (await database.Database.GetAppliedMigrationsAsync(cancellationToken)).ToArray();
            if (!applied.SequenceEqual(approved.Take(applied.Length)))
                throw new InvalidOperationException("The database migration history is outside the approved sequence.");
            if (applied.Length == 0 && Convert.ToInt32(await ScalarAsync(connection,
                "SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME <> '__EFMigrationsHistory'",
                null, cancellationToken)) != 0)
                throw new InvalidOperationException("The first migration requires an empty staging database.");

            await database.GetService<IMigrator>().MigrateAsync(ApprovedTarget, cancellationToken);
            await DatabaseSeeder.SeedAsync(database, cancellationToken);
            return ApprovedCount - applied.Length;
        }
        finally
        {
            try
            {
                if (locked)
                    await ScalarAsync(connection, "SELECT RELEASE_LOCK(@name)", lockName, CancellationToken.None);
            }
            finally { await database.Database.CloseConnectionAsync(); }
        }
    }

    private static async Task<object?> ScalarAsync(DbConnection connection, string sql, string? lockName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (lockName is not null)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@name";
            parameter.Value = lockName;
            command.Parameters.Add(parameter);
        }
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
