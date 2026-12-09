using MySql.Data.MySqlClient;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Web.Deployment;

internal static class StagingConfiguration
{
    internal static string ConnectionDatabase(IConfiguration configuration)
    {
        try
        {
            if (configuration["Database:Provider"] == "Microting")
            {
                var mariaDb = new MySqlConnector.MySqlConnectionStringBuilder(configuration.GetConnectionString("Rawnaq") ?? "");
                if (mariaDb.SslMode == MySqlConnector.MySqlSslMode.VerifyFull && !string.IsNullOrWhiteSpace(mariaDb.Database) &&
                    !string.IsNullOrWhiteSpace(mariaDb.Server) && !string.IsNullOrWhiteSpace(mariaDb.UserID) &&
                    !string.IsNullOrEmpty(mariaDb.Password))
                    return mariaDb.Database;
            }
            else
            {
                var connection = new MySqlConnectionStringBuilder(configuration.GetConnectionString("Rawnaq") ?? "");
                if (connection.SslMode == MySqlSslMode.VerifyFull && !string.IsNullOrWhiteSpace(connection.Database) &&
                    !string.IsNullOrWhiteSpace(connection.Server) && !string.IsNullOrWhiteSpace(connection.UserID) &&
                    !string.IsNullOrEmpty(connection.Password))
                    return connection.Database;
            }
        }
        catch (ArgumentException) { }
        throw new InvalidOperationException("Set the Staging database connection with credentials and SslMode=VerifyFull.");
    }

    internal static async Task<int> InitializeAsync(WebApplication app, string? confirmation)
    {
        if (!app.Environment.IsStaging() || string.IsNullOrWhiteSpace(confirmation))
        {
            Console.Error.WriteLine("Use --initialize-staging-db <database> with the Staging environment.");
            return 1;
        }

        try
        {
            if (!string.Equals(ConnectionDatabase(app.Configuration), confirmation, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("The configured database and explicit target must match.");
                return 1;
            }

            await using var scope = app.Services.CreateAsyncScope();
            var count = await scope.ServiceProvider.GetRequiredService<StagingDatabaseInitializer>().InitializeAsync(confirmation);
            Console.WriteLine($"Staging database ready. Applied {count} migrations and verified the platform seed.");
            return 0;
        }
        catch (InvalidOperationException error) when (error.Source is "Rawnaq.Web" or "Rawnaq.Infrastructure")
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Console.Error.WriteLine("Staging initialization failed. Inspect the database migration history and restore a verified backup if a migration applied partially.");
            return 1;
        }
    }
}
