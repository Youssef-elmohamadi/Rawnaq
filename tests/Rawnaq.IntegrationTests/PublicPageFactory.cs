using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Rawnaq.Tests;

// Public-page hosts must never pick up a workstation database from Development user secrets.
public sealed class PublicPageFactory(string environment = "Testing") : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Rawnaq"] = "",
                ["RecoveryQueue:TestDirectory"] = Path.Combine(Path.GetTempPath(), $"rawnaq-public-{Guid.NewGuid():N}")
            }));
    }
}
