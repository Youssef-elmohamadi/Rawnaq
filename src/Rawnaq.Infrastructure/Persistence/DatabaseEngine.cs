using Microsoft.EntityFrameworkCore;

namespace Rawnaq.Infrastructure.Persistence;

internal enum DatabaseEngine { MySql, MariaDb }

internal static class DatabaseProvider
{
    internal static DatabaseEngine Parse(string? engine, string? provider) => (engine, provider) switch
    {
        (null or "MySql", null or "Oracle") => DatabaseEngine.MySql,
        ("MariaDb", "Microting") => DatabaseEngine.MariaDb,
        _ => throw new InvalidOperationException("Use Database:Engine and Database:Provider as MySql/Oracle or MariaDb/Microting.")
    };

    internal static void Configure(DbContextOptionsBuilder options, string? connection, DatabaseEngine engine)
    {
        if (engine == DatabaseEngine.MariaDb)
        {
            var server = new MariaDbServerVersion(new Version(10, 11, 19));
            if (string.IsNullOrWhiteSpace(connection))
                options.UseMySql(server);
            else
                options.UseMySql(connection, server);
        }
        else if (string.IsNullOrWhiteSpace(connection))
            options.UseMySQL();
        else
            options.UseMySQL(connection);
    }

    internal static DatabaseEngine For(RawnaqDbContext context) => context.Database.ProviderName == "MySql.EntityFrameworkCore"
        ? DatabaseEngine.MySql : DatabaseEngine.MariaDb;

    internal static bool IsDuplicateKey(DbUpdateException error) => error.GetBaseException() is
        MySql.Data.MySqlClient.MySqlException { Number: 1062 } or MySqlConnector.MySqlException { Number: 1062 };

    internal static bool MatchesVersion(string version, DatabaseEngine engine) => engine switch
    {
        DatabaseEngine.MySql => version.StartsWith("8.4.", StringComparison.Ordinal) &&
            !version.Contains("MariaDB", StringComparison.OrdinalIgnoreCase),
        DatabaseEngine.MariaDb => version.StartsWith("10.11.", StringComparison.Ordinal) &&
            version.Contains("MariaDB", StringComparison.OrdinalIgnoreCase),
        _ => false
    };
}
