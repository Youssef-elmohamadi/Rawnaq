using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class StagingDeploymentTests
{
    private const string Fixture = "rawnaq_staging_test";
    private const string ConnectionVariable = "RAWNAQ_STAGING_TEST_MYSQL";

    public static bool HasDedicatedSchema => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable));

    [Fact(Skip = "A separate disposable staging schema is required.", SkipUnless = nameof(HasDedicatedSchema))]
    public async Task ExplicitInitializationAppliesElevenMigrationsAndRepeatsWithoutDuplicateRows()
    {
        var connection = new MySql.Data.MySqlClient.MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(ConnectionVariable)!);
        Assert.Equal(Fixture, connection.Database);
        Assert.Equal("127.0.0.1", connection.Server);
        Assert.Equal(Environment.GetEnvironmentVariable("RAWNAQ_IDENTITY_TEST_PORT"), connection.Port.ToString());
        var token = TestContext.Current.CancellationToken;
        var options = TestDatabase.Options(connection.ConnectionString);

        await using (var rejected = new RawnaqDbContext(options))
        {
            var initializer = new StagingDatabaseInitializer(rejected);
            await Assert.ThrowsAsync<InvalidOperationException>(() => initializer.InitializeAsync("different_database", token));
            Assert.Empty(await rejected.Database.GetAppliedMigrationsAsync(token));
        }
        await using (var database = new RawnaqDbContext(options))
        {
            Assert.Equal(11, await new StagingDatabaseInitializer(database).InitializeAsync(Fixture, token));
            Assert.Equal(11, (await database.Database.GetAppliedMigrationsAsync(token)).Count());
            Assert.Equal(5, await database.Roles.CountAsync(token));
            Assert.Equal(23, await database.PlatformPermissions.CountAsync(token));
            Assert.Equal(45, await database.PlatformRolePermissions.CountAsync(token));
            Assert.False((await database.PlatformAccessGuards.SingleAsync(token)).Initialized);
            Assert.Empty(await database.Users.ToListAsync(token));
        }
        await using (var rerun = new RawnaqDbContext(options))
        {
            Assert.Equal(0, await new StagingDatabaseInitializer(rerun).InitializeAsync(Fixture, token));
            Assert.Equal(5, await rerun.Roles.CountAsync(token));
            Assert.Equal(23, await rerun.PlatformPermissions.CountAsync(token));
            Assert.Equal(45, await rerun.PlatformRolePermissions.CountAsync(token));
            Assert.Empty(await rerun.Users.ToListAsync(token));
        }
    }

    [Theory]
    [InlineData("8.4.13", true)]
    [InlineData("10.10.7-MariaDB", false)]
    [InlineData("8.0.45", false)]
    public void RequiresTheApprovedEngine(string version, bool expected)
        => Assert.Equal(expected, DatabaseProvider.MatchesVersion(version, DatabaseEngine.MySql));

    [Theory]
    [InlineData("10.11.19-MariaDB", true)]
    [InlineData("10.10.7-MariaDB", false)]
    [InlineData("8.4.13", false)]
    public void RequiresTheApprovedMariaDbSeries(string version, bool expected)
        => Assert.Equal(expected, DatabaseProvider.MatchesVersion(version, DatabaseEngine.MariaDb));

    [Fact]
    public void ModelMatchesTheMigrationSnapshot()
    {
        using var database = new RawnaqDbContext(TestDatabase.Options(""));
        Assert.False(database.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData("missing-file", "DP-PFX-PATH")]
    [InlineData("missing-password", "DP-PFX-PASSWORD-MISSING")]
    [InlineData("wrong-password", "DP-PFX-PASSWORD-OR-DAMAGED")]
    [InlineData("invalid-pfx", "DP-PFX-IMPORT")]
    [InlineData("certificate-only", "DP-PFX-PRIVATE-KEY-MISSING")]
    public void StagingDiagnosesPfxFailuresWithoutExposingSecrets(string scenario, string expected)
    {
        using var rsa = RSA.Create(2048);
        using var cert = new CertificateRequest("CN=Rawnaq Staging Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        using var publicCert = X509CertificateLoader.LoadCertificate(cert.RawData);
        var root = Directory.CreateTempSubdirectory("rawnaq-pfx-diagnostics-");
        var password = Guid.NewGuid().ToString("N");
        var suppliedPassword = scenario switch
        {
            "missing-password" => "",
            "wrong-password" => Guid.NewGuid().ToString("N"),
            _ => password
        };

        try
        {
            var path = Path.Combine(root.FullName, "staging.pfx");
            if (scenario == "invalid-pfx")
                File.WriteAllBytes(path, "not a PKCS#12 file"u8.ToArray());
            else if (scenario != "missing-file")
                File.WriteAllBytes(path, (scenario == "certificate-only" ? publicCert : cert).Export(X509ContentType.Pfx, password));

            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Staging");
                builder.UseSetting("DataProtection:KeysDirectory", Path.Combine(root.FullName, "keys"));
                builder.UseSetting("DataProtection:CertificatePath", path);
                builder.UseSetting("DataProtection:CertificatePassword", suppliedPassword);
            });
            var error = Assert.Throws<InvalidOperationException>(() => app.CreateClient());
            Assert.Contains(expected, error.Message);
            Assert.DoesNotContain(password, error.ToString());
            if (suppliedPassword.Length != 0)
                Assert.DoesNotContain(suppliedPassword, error.ToString());
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StagingRedirectsToHttpsAndGatesTestRegistration(bool useTestLegal)
    {
        var root = Directory.CreateTempSubdirectory("rawnaq-staging-host-");
        var token = TestContext.Current.CancellationToken;
        try
        {
            using var logs = new RegistrationStartupLog();
            var certificate = Path.Combine(root.FullName, "staging.pfx");
            var password = Guid.NewGuid().ToString("N");
            using var rsa = RSA.Create(2048);
            using var cert = new CertificateRequest("CN=Rawnaq Staging Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            await File.WriteAllBytesAsync(certificate,
                cert.ExportPkcs12(Pkcs12ExportPbeParameters.Pbes2Aes256Sha256, password), token);
            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.UseEnvironment("Staging");
                builder.UseSetting("DataProtection:CertificatePath", certificate);
                builder.UseSetting("DataProtection:CertificatePassword", password);
                builder.UseSetting("DataProtection:KeysDirectory", Path.Combine(root.FullName, "keys"));
                builder.UseSetting("RecoveryQueue:Directory", Path.Combine(root.FullName, "queue"));
                builder.UseSetting("ConnectionStrings:Rawnaq",
                    $"Server=127.0.0.1;Port=1;Database={Fixture};Uid=fixture;Pwd={password};SslMode=VerifyFull");
                builder.UseSetting("Registration:UseDevelopmentLegal", "true");
                builder.UseSetting("Registration:UseStagingTestLegal", useTestLegal.ToString());
                builder.UseSetting("Registration:PublicOrigin", "https://localhost/");
                builder.UseSetting("Smtp:Host", "smtp.example.invalid");
                builder.UseSetting("Smtp:From", "test@example.invalid");
                builder.UseSetting("Smtp:Username", "test@example.invalid");
                builder.UseSetting("Smtp:Password", password);
            });
            using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var startup = Assert.IsType<string>(logs.Message);
            Assert.Contains("EffectiveEnvironment=Staging", startup);
            Assert.Contains($"RegistrationAvailable={useTestLegal}", startup);
            Assert.Contains("PublicOriginValid=True", startup);
            Assert.Contains("MailSenderAvailable=True", startup);
            Assert.DoesNotContain(password, startup);
            Assert.DoesNotContain("test@example.invalid", startup);
            using var redirect = await client.GetAsync("/health/live", token);
            Assert.Equal(HttpStatusCode.TemporaryRedirect, redirect.StatusCode);
            Assert.Equal("https", redirect.Headers.Location!.Scheme);
            Assert.Contains("noarchive", redirect.Headers.GetValues("X-Robots-Tag").Single());
            using var robots = await client.GetAsync("https://localhost/robots.txt", token);
            Assert.Contains("Disallow: /", await robots.Content.ReadAsStringAsync(token));
            foreach (var route in new[] { "/Development/Navigation", "/DesignSystem" })
            {
                using var response = await client.GetAsync("https://localhost" + route, token);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Contains("noindex", response.Headers.GetValues("X-Robots-Tag").Single());
            }
            foreach (var route in new[] { "/Account/TestLegal?document=terms", "/Account/TestLegal?document=privacy", "/Account/Register" })
            {
                using var response = await client.GetAsync("https://localhost" + route, token);
                Assert.Equal(useTestLegal ? HttpStatusCode.OK : HttpStatusCode.NotFound, response.StatusCode);
                Assert.Contains("noindex", response.Headers.GetValues("X-Robots-Tag").Single());
            }
            foreach (var route in new[] { "/", "/Account/Login" })
            {
                using var response = await client.GetAsync("https://localhost" + route + "?culture=ar", token);
                var html = await response.Content.ReadAsStringAsync(token);
                Assert.Equal(useTestLegal, html.Contains("/Account/Register?culture=ar", StringComparison.Ordinal));
            }
            Assert.Contains(Directory.GetFiles(Path.Combine(root.FullName, "keys"), "key-*.xml"),
                file => File.ReadAllText(file).Contains("encryptedSecret", StringComparison.Ordinal));
        }
        finally { root.Delete(recursive: true); }
    }

    private sealed class RegistrationStartupLog : ILoggerProvider, ILogger
    {
        public string? Message { get; private set; }
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            if (message.StartsWith("Rawnaq registration startup.", StringComparison.Ordinal))
                Message = message;
        }
        public void Dispose() { }
    }
}
