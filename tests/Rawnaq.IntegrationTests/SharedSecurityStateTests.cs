using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using static Rawnaq.IntegrationTests.RegistrationDatabaseTests;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class SharedSecurityStateTests
{
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact(Skip = "Dedicated isolated MySQL credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task TwoLocalApplicationInstancesShareCountersChallengesAndProtectedKeys()
    {
        var token = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        await using var ddl = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>().UseMySQL(migration.ConnectionString).Options);
        await ddl.Database.MigrateAsync(token);
        var scratch = Directory.CreateTempSubdirectory("rawnaq-policy-test-");
        try
        {
            var keys = Path.Combine(scratch.FullName, "keys");
            var certificate = Path.Combine(scratch.FullName, "host.pfx");
            var passphrase = Guid.NewGuid().ToString("N");
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Rawnaq Isolated Tests", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            await File.WriteAllBytesAsync(certificate, cert.Export(X509ContentType.Pfx, passphrase), token);
            using var first = Host();
            first.UseKestrel(0);
            using var firstClient = first.CreateClient();
            var firstKeys = first.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Rawnaq.PolicyFixture");
            var protectedValue = firstKeys.Protect("disposable fixture");
            using var second = Host();
            second.UseKestrel(0);
            using var secondClient = second.CreateClient();
            var secondKeys = second.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Rawnaq.PolicyFixture");
            Assert.Equal("disposable fixture", secondKeys.Unprotect(protectedValue));
            Assert.All(Directory.EnumerateFiles(keys, "key-*.xml"), path =>
                Assert.Contains("encryptedSecret", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase));
            Assert.NotEmpty(Directory.EnumerateFiles(keys, "key-*.xml"));

            var counters = new[] { first.Services.GetRequiredService<ISharedAttemptLimit>(), second.Services.GetRequiredService<ISharedAttemptLimit>() };
            var name = "fixture:" + Guid.NewGuid().ToString("N");
            var period = TimeSpan.FromMinutes(1);
            var verdicts = await Task.WhenAll(Enumerable.Range(0, 30).Select(i => counters[i % 2].AllowAsync(name, 15, period, token)));
            Assert.Equal(15, verdicts.Count(allowed => allowed));
            Assert.False(await counters[1].AllowAsync(name, 15, period, token));
            Assert.True(await counters[1].AllowAsync(name + ":other", 15, period, token));

            var http = new[] { firstClient, secondClient };
            for (var attempt = 0; attempt <= 20; attempt++)
            {
                using var post = new HttpRequestMessage(HttpMethod.Post, "/Account/Login?culture=en");
                post.Headers.TryAddWithoutValidation("X-Forwarded-For", "192.0.2.248");
                using var response = await http[attempt % 2].SendAsync(post, token);
                Assert.Equal(attempt < 20 ? HttpStatusCode.BadRequest : HttpStatusCode.TooManyRequests, response.StatusCode);
            }

            var firstChallenges = first.Services.GetRequiredService<IdentityAttemptThrottle>();
            var secondChallenges = second.Services.GetRequiredService<IdentityAttemptThrottle>();
            var challenge = Guid.NewGuid().ToString("N");
            Assert.False(await firstChallenges.RecordChallengeFailureAsync(challenge, token));
            Assert.False(await secondChallenges.RecordChallengeFailureAsync(challenge, token));
            Assert.True(await firstChallenges.RecordChallengeFailureAsync(challenge, token));
            Assert.True(await secondChallenges.IsChallengeRevokedAsync(challenge, token));
            first.Dispose();
            using var restarted = Host();
            using var restartedClient = restarted.CreateClient();
            Assert.True(await restarted.Services.GetRequiredService<IdentityAttemptThrottle>().IsChallengeRevokedAsync(challenge, token));
            Assert.False(await restarted.Services.GetRequiredService<ISharedAttemptLimit>().AllowAsync(name, 15, period, token));

            WebApplicationFactory<Program> Host() => new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            {
                host.UseEnvironment("Testing");
                host.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
                host.UseSetting("ReverseProxy:KnownProxies:0", "127.0.0.1");
                host.UseSetting("ConnectionStrings:Rawnaq", runtime.ConnectionString);
                host.UseSetting("DataProtection:KeysDirectory", keys);
                host.UseSetting("DataProtection:CertificatePath", certificate);
                host.UseSetting("DataProtection:CertificatePassword", passphrase);
            });
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }
}
