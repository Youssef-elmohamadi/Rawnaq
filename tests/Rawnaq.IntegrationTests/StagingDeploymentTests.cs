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
    public async Task ExplicitInitializationUpgradesWalletAndRepeatsWithoutDuplicateRows()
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
            await database.Database.MigrateAsync("20261218172547_WalletAndPricing", token);
            Assert.Equal(14, (await database.Database.GetAppliedMigrationsAsync(token)).Count());
            Assert.Equal(2, await new StagingDatabaseInitializer(database).InitializeAsync(Fixture, token));
            var migrations = (await database.Database.GetAppliedMigrationsAsync(token)).ToArray();
            Assert.Equal(16, migrations.Length);
            Assert.Equal("20261218182237_AiProcessing", migrations[^2]);
            Assert.Equal("20261222133345_ProviderAttemptMetering", migrations[^1]);
            Assert.Equal(5, await database.Roles.CountAsync(token));
            Assert.Equal(28, await database.PlatformPermissions.CountAsync(token));
            Assert.Equal(52, await database.PlatformRolePermissions.CountAsync(token));
            Assert.False((await database.PlatformAccessGuards.SingleAsync(token)).Initialized);
            Assert.Empty(await database.Users.ToListAsync(token));
        }
        await using (var rerun = new RawnaqDbContext(options))
        {
            Assert.Equal(0, await new StagingDatabaseInitializer(rerun).InitializeAsync(Fixture, token));
            Assert.Equal(5, await rerun.Roles.CountAsync(token));
            Assert.Equal(28, await rerun.PlatformPermissions.CountAsync(token));
            Assert.Equal(52, await rerun.PlatformRolePermissions.CountAsync(token));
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
    [InlineData("test-legal", null)]
    [InlineData("external-legal", null)]
    [InlineData("missing-legal", "STG-LEGAL")]
    [InlineData("invalid-smtp", "STG-SMTP")]
    [InlineData("invalid-origin", "STG-ORIGIN")]
    [InlineData("wildcard-host", "STG-HOSTS")]
    [InlineData("alias-with-port", "STG-HOSTS")]
    [InlineData("wrong-database", "STG-DB-TARGET")]
    [InlineData("insecure-database", "STG-DB-TLS")]
    [InlineData("public-queue", "STG-QUEUE")]
    public async Task StagingRequiresWorkingAccountConfigurationAndKeepsHostedSecurity(string scenario, string? diagnostic)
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
            var useTestLegal = scenario != "external-legal" && scenario != "missing-legal";
            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.UseEnvironment("Staging");
                builder.UseSetting("DataProtection:CertificatePath", certificate);
                builder.UseSetting("DataProtection:CertificatePassword", password);
                builder.UseSetting("DataProtection:KeysDirectory", Path.Combine(root.FullName, "keys"));
                builder.UseSetting("RecoveryQueue:Directory", scenario == "public-queue" ? "wwwroot/queue" : Path.Combine(root.FullName, "queue"));
                builder.UseSetting("Database:StagingName", Fixture);
                var db = scenario == "wrong-database" ? "different_database" : Fixture;
                var ssl = scenario == "insecure-database" ? "None" : "VerifyFull";
                builder.UseSetting("ConnectionStrings:Rawnaq",
                    $"Server=127.0.0.1;Port=1;Database={db};Uid=fixture;Pwd={password};SslMode={ssl}");
                builder.UseSetting("Registration:UseDevelopmentLegal", "true");
                builder.UseSetting("Registration:UseStagingTestLegal", useTestLegal.ToString());
                builder.UseSetting("AllowedHosts", scenario switch
                {
                    "wildcard-host" => "localhost;*",
                    "alias-with-port" => "localhost;alias.example.invalid:443",
                    _ => "localhost"
                });
                builder.UseSetting("Registration:PublicOrigin", scenario == "invalid-origin" ? "http://localhost/" : "https://localhost/");
                if (scenario == "external-legal")
                {
                    builder.UseSetting("Registration:TermsUrl", "https://legal.example.invalid/terms");
                    builder.UseSetting("Registration:PrivacyUrl", "https://legal.example.invalid/privacy");
                    builder.UseSetting("Registration:TermsVersion", "terms-v1");
                    builder.UseSetting("Registration:PrivacyVersion", "privacy-v1");
                }
                builder.UseSetting("Smtp:Host", "smtp.example.invalid");
                builder.UseSetting("Smtp:Port", scenario == "invalid-smtp" ? password : "587");
                builder.UseSetting("Smtp:From", "test@example.invalid");
                builder.UseSetting("Smtp:Username", "test@example.invalid");
                builder.UseSetting("Smtp:Password", password);
            });
            if (diagnostic is not null)
            {
                var error = Assert.Throws<InvalidOperationException>(() => app.CreateClient());
                Assert.Contains(diagnostic, error.Message);
                Assert.DoesNotContain(password, error.ToString());
                Assert.DoesNotContain(password, logs.Message ?? "");
                return;
            }

            using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
            var startup = Assert.IsType<string>(logs.Message);
            Assert.Contains("EffectiveEnvironment=Staging", startup);
            Assert.Contains("RegistrationAvailable=True", startup);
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
            foreach (var route in new[] { "/Account/TestLegal?document=terms", "/Account/TestLegal?document=privacy" })
            {
                using var response = await client.GetAsync("https://localhost" + route, token);
                Assert.Equal(useTestLegal ? HttpStatusCode.OK : HttpStatusCode.NotFound, response.StatusCode);
                if (useTestLegal)
                {
                    var notice = await response.Content.ReadAsStringAsync(token);
                    Assert.Contains("not an approved commercial agreement", notice);
                    Assert.Contains("Use test information only.", notice);
                }
                Assert.Contains("noindex", response.Headers.GetValues("X-Robots-Tag").Single());
            }
            using var register = await client.GetAsync("https://localhost/Account/Register", token);
            Assert.Equal(HttpStatusCode.OK, register.StatusCode);
            Assert.Contains(register.Headers.GetValues("Set-Cookie"), cookie =>
                cookie.StartsWith("__Host-Rawnaq.Antiforgery=", StringComparison.Ordinal) &&
                cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase));
            if (!useTestLegal)
                Assert.Contains("https://legal.example.invalid/terms", await register.Content.ReadAsStringAsync(token));
            using var recovery = await client.GetAsync("https://localhost/Account/Password/forgot", token);
            Assert.Equal(HttpStatusCode.OK, recovery.StatusCode);
            foreach (var route in new[] { "/Account/Team/1", "/Account/TwoFactor", "/Admin" })
            {
                using var protectedPage = await client.GetAsync("https://localhost" + route, token);
                Assert.Equal(HttpStatusCode.Redirect, protectedPage.StatusCode);
            }
            foreach (var route in new[] { "/", "/Account/Login" })
            {
                using var response = await client.GetAsync("https://localhost" + route + "?culture=ar", token);
                var html = await response.Content.ReadAsStringAsync(token);
                Assert.Contains("/Account/Register?culture=ar", html);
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
