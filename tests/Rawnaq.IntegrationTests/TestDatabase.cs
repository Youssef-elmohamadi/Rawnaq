using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.IntegrationTests;

internal static class TestDatabase
{
    internal static IConfiguration Configuration { get; } = new ConfigurationBuilder().AddEnvironmentVariables().Build();
    private static DatabaseEngine Engine => DatabaseProvider.Parse(Configuration["Database:Engine"], Configuration["Database:Provider"]);

    internal static DbContextOptions<RawnaqDbContext> Options(string connection)
    {
        var builder = new DbContextOptionsBuilder<RawnaqDbContext>();
        DatabaseProvider.Configure(builder, connection, Engine);
        return builder.Options;
    }

    internal static async Task<DbException> AssertServerErrorAsync(Func<Task> action, int? number = null)
    {
        if (Engine == DatabaseEngine.MariaDb)
        {
            var error = await Assert.ThrowsAsync<MySqlConnector.MySqlException>(action);
            if (number.HasValue)
                Assert.Equal(number.Value, error.Number);
            return error;
        }

        var oracleError = await Assert.ThrowsAsync<MySql.Data.MySqlClient.MySqlException>(action);
        if (number.HasValue)
            Assert.Equal(number.Value, oracleError.Number);
        return oracleError;
    }
}
