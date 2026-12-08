using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string? connectionString)
    {
        if (!string.IsNullOrWhiteSpace(connectionString))
            services.AddDbContext<RawnaqDbContext>(options => options.UseMySQL(connectionString));

        services.AddHealthChecks()
            .AddCheck<MySqlReadinessCheck>("mysql", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));

        return services;
    }
}
