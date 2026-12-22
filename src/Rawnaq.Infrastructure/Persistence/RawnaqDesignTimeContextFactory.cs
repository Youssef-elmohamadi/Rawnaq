using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using MySql.Data.MySqlClient;

namespace Rawnaq.Infrastructure.Persistence;

public sealed class RawnaqDesignTimeContextFactory : IDesignTimeDbContextFactory<RawnaqDbContext>
{
    public RawnaqDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("RAWNAQ_IDENTITY_MIGRATION_MYSQL");
        var builder = new DbContextOptionsBuilder<RawnaqDbContext>();
        if (string.IsNullOrWhiteSpace(connection))
            DatabaseProvider.Configure(builder, null, DatabaseProvider.Parse(
                Environment.GetEnvironmentVariable("Database__Engine"), Environment.GetEnvironmentVariable("Database__Provider")));
        else
        {
            var target = new MySqlConnectionStringBuilder(connection);
            if (target.Server != "127.0.0.1" || target.Port != 3307 || target.Database != "rawnaq_identity_test" ||
                string.IsNullOrWhiteSpace(target.UserID) || target.UserID.Equals("root", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Identity migration tools require the dedicated loopback test database.");

            builder.UseMySQL(target.ConnectionString);
        }
        return new RawnaqDbContext(builder.Options);
    }
}
