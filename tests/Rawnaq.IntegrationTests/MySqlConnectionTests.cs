using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Infrastructure;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.IntegrationTests;

public sealed class MySqlConnectionTests
{
    private const string ConnectionVariable = "RAWNAQ_TEST_MYSQL";

    public static bool MySqlConfigured =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable));

    [Fact(Skip = "An isolated MySQL 8.4 instance and RAWNAQ_TEST_MYSQL are required.",
        SkipUnless = nameof(MySqlConfigured))]
    public async Task ProviderConnectsToIsolatedMySqlWithoutBusinessTables()
    {
        await using var services = new ServiceCollection().AddLogging()
            .AddInfrastructure(Environment.GetEnvironmentVariable(ConnectionVariable))
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();

        Assert.Empty(database.Model.GetEntityTypes());
        Assert.True(await database.Database.CanConnectAsync(TestContext.Current.CancellationToken));
    }
}
