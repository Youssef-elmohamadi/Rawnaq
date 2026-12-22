using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace RawnaqQA;

internal static class Launcher
{
    internal static string Stage = "isolated preflight";

    internal static void Require(bool condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (condition) return;
        Stage += $" (check line {line})";
        throw new InvalidOperationException();
    }

    [STAThread]
    public static int Main(string[] args) => ExecuteAsync(args).GetAwaiter().GetResult();

    private static async Task<int> ExecuteAsync(string[] args)
    {
        try
        {
            var mode = args[0];
            var initialize = mode == "Initialize";
            var dir = Environment.GetEnvironmentVariable("RAWNAQ_QA_RUN")!;
            Require(File.ReadAllText(Path.Combine(dir, "owner")) == Path.GetFileName(dir) &&
                File.Exists(Path.Combine(dir, "running")) && Path.GetFileName(dir).StartsWith("Rawnaq-QA-"));
            if (mode == "Status")
            {
                Stage = "live HTTPS readiness";
                var report = File.ReadAllLines(Path.Combine(dir, "ready"));
                var uri = new Uri(report[0].Split(' ')[1]);
                Require(uri.Scheme == "https" && uri.Host == "127.0.0.1");
                using var probe = new HttpClient(new HttpClientHandler
                {
                    UseProxy = false, AllowAutoRedirect = false,
                    ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                        cert?.GetCertHashString(HashAlgorithmName.SHA256) == report[1].Split(' ')[2]
                }) { Timeout = TimeSpan.FromSeconds(10) };
                Require(await probe.GetStringAsync(uri) == "Healthy");
                Console.WriteLine(report[0]);
                return 0;
            }
            if (mode is "Password" or "Mfa" or "Mail" or "Delivery")
            {
                Stage = "private pickup (check recipient, delivery and session)";
                var recipient = Environment.GetEnvironmentVariable("RAWNAQ_QA_RECIPIENT")!;
                var pickup = new PrivatePickup(dir);
                if (mode == "Delivery")
                    Console.WriteLine(pickup.Read(mode, recipient));
                else
                    pickup.Copy(mode, recipient);
                return 0;
            }
            Require(mode is "Initialize" or "Start" or "Verify");
            var variable = initialize ? "RAWNAQ_IDENTITY_MIGRATION_MYSQL" : "RAWNAQ_IDENTITY_TEST_MYSQL";
            var target = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(variable));
            Environment.SetEnvironmentVariable(variable, null);
            Require(target.Server == "127.0.0.1" && target.Port is >= 49152 and <= 65535 &&
                target.Port.ToString() == Environment.GetEnvironmentVariable("RAWNAQ_IDENTITY_TEST_PORT") &&
                target.UserID == (initialize ? "rawnaq_release_ddl" : "rawnaq_release_run") &&
                target.Database == "rawnaq_identity_test" && !string.IsNullOrEmpty(target.Password) &&
                target.SslMode == MySqlSslMode.Required);

            await using (var connection = new MySqlConnection(target.ConnectionString))
            {
                await connection.OpenAsync();
                using var check = new MySqlCommand("SELECT DATABASE(), @@datadir, @@port, @@bind_address, CURRENT_USER()", connection);
                await using var row = await check.ExecuteReaderAsync();
                Require(await row.ReadAsync() && row.GetString(0) == target.Database &&
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(row.GetString(1))).Equals(
                        Path.Combine(dir, "data"), StringComparison.OrdinalIgnoreCase) &&
                    row.GetInt32(2) == target.Port && row.GetString(3) == target.Server &&
                    row.GetString(4) == target.UserID + "@localhost");
            }
            if (initialize)
            {
                Stage = "explicit migration manifest and baseline seed";
                await using var db = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
                    .UseMySQL(target.ConnectionString).Options);
                var count = await new StagingDatabaseInitializer(db).InitializeAsync(target.Database);
                Require(db.Database.GetMigrations().SequenceEqual(await db.Database.GetAppliedMigrationsAsync()));
                Console.WriteLine($"Explicit local initialization completed ({count} migrations).");
                return 0;
            }

            await RunAsync(dir, target.ConnectionString, mode == "Start");
            return 0;
        }
        catch (Exception error)
        {
            var cause = error.GetBaseException();
            var code = cause is MySqlException mysql ? $" #{mysql.Number}" : $" 0x{cause.HResult:X8}";
            Console.Error.WriteLine($"QA failed at {Stage} ({cause.GetType().Name}{code}).");
            return 1;
        }
    }

    private static async Task RunAsync(string dir, string runtime, bool interactive)
    {
        Stage = "temporary HTTPS certificate";
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var temporary = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(30));
        // Windows Schannel needs an imported private key. Keep the PFX in memory only.
        using var certificate = X509CertificateLoader.LoadPkcs12(temporary.Export(X509ContentType.Pfx), null);
        Stage = "Testing HTTPS host";
        var pickup = new PrivatePickup(dir);
        var mailbox = new Mailbox(pickup);
        var keys = Path.Combine(dir, "keys");
        var storage = Path.Combine(dir, "private");
        Environment.SetEnvironmentVariable("DataProtection__KeysDirectory", keys);
        Environment.SetEnvironmentVariable("DataProtection__ProtectWithDpapi", "true");
        await using var factory = new WebApplicationFactory<global::Program>();
        await using var app = factory.WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.UseContentRoot(Path.GetFullPath("src/Rawnaq.Web"));
            host.ConfigureLogging(log => log.ClearProviders());
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Rawnaq"] = runtime,
                ["AllowedHosts"] = "127.0.0.1",
                ["Registration:PublicOrigin"] = "",
                ["Storage:PrivateDirectory"] = storage,
                ["RecoveryQueue:TestDirectory"] = Path.Combine(dir, "recovery"),
                ["AI:Gemini:UnbilledConfirmed"] = "false",
                ["AI:Gemini:ApiKey"] = ""
            }));
            host.ConfigureServices(services => services.AddSingleton<IEmailService>(mailbox));
        });
        app.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps(certificate)));
        app.StartServer();
        var services = app.Services;
        var endpoint = new Uri(services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
        Require(endpoint.Scheme == "https" && endpoint.Host == "127.0.0.1" &&
            services.GetRequiredService<IWebHostEnvironment>().EnvironmentName == "Testing" &&
            services.GetRequiredService<IEmailService>() == mailbox &&
            services.GetRequiredService<IConfiguration>().GetConnectionString("Rawnaq") == runtime);
        mailbox.Origin = endpoint;

        var pass5 = Environment.GetEnvironmentVariable("RAWNAQ_QA_PASS5") == "1";
        var config = services.GetRequiredService<IConfiguration>();
        Require(config["Storage:PrivateDirectory"] == storage && config["DataProtection:KeysDirectory"] == keys &&
            config["AI:Gemini:UnbilledConfirmed"] == "false" && string.IsNullOrEmpty(config["AI:Gemini:ApiKey"]) &&
            Environment.GetEnvironmentVariable("TEMP") == dir &&
            !File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint));
        var scenario = new Scenario(services, endpoint, certificate, mailbox, pickup, !interactive,
            pass5 ? Path.Combine(dir, "fixtures") : null);
        await scenario.CheckHealthAsync();
        await scenario.SeedAsync();
        Stage = "private storage and key ring";
        Require(Directory.EnumerateFiles(keys, "key-*.xml").Any() &&
            Directory.EnumerateFiles(storage, "*", SearchOption.AllDirectories).Any());
        await scenario.CheckHealthAsync();
        if (pass5 && interactive) File.WriteAllText(Path.Combine(dir, "pass5-ready"), "");
        var report = $"READY {endpoint}health/ready HTTP 200 Healthy (runtime)\nHTTPS SHA-256 {certificate.GetCertHashString(HashAlgorithmName.SHA256)}";
        await File.WriteAllTextAsync(Path.Combine(dir, "ready.tmp"), report);
        File.Move(Path.Combine(dir, "ready.tmp"), Path.Combine(dir, "ready"));
        Console.WriteLine(report);
        var stop = Path.Combine(dir, "stop");
        if (!interactive)
        {
            Console.WriteLine("Verify will stop automatically in 30 seconds. Stop by RunId is available now.");
            for (var i = 0; i < 60 && !File.Exists(stop); i++) await Task.Delay(500);
            return;
        }
        while (!File.Exists(stop))
        {
            if (pass5 && File.Exists(Path.Combine(dir, "trial-request")))
            {
                pass5 = false;
                // The private marker has no arguments. Only the fixed, zero-credit QA quote is eligible.
                try
                {
                    await scenario.SettleTrialAsync();
                    File.WriteAllText(Path.Combine(dir, "trial-settled"), "");
                }
                catch (Exception error)
                {
                    File.WriteAllText(Path.Combine(dir, "trial-failed"), error.GetType().Name);
                }
            }
            await Task.Delay(500);
        }
    }
}
