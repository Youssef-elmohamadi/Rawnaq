using System.Data.Common;
using System.Text;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Accounts;

internal static class PlatformBootstrapCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, IConfiguration configuration, bool sealAuthenticators)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            return 1;

        var connection = new DbConnectionStringBuilder { ConnectionString = configuration.GetConnectionString("Rawnaq") ?? "" };
        if (!connection.TryGetValue("Database", out var database) || string.IsNullOrWhiteSpace(database?.ToString()))
        {
            Console.Error.WriteLine("Set the database connection using protected configuration.");
            return 1;
        }

        Console.Write("Confirm the configured database name: ");
        if (!string.Equals(Console.ReadLine(), database.ToString(), StringComparison.Ordinal))
            return 1;
        var health = await services.GetRequiredService<HealthCheckService>().CheckHealthAsync(check => check.Name == "mysql");
        if (!health.Entries.TryGetValue("mysql", out var databaseHealth) || databaseHealth.Status != HealthStatus.Healthy)
        {
            Console.Error.WriteLine("Database preflight failed. Check the connection, TLS, credentials and migration history.");
            return 1;
        }
        Console.WriteLine("Database connection verified.");
        await using var scope = services.CreateAsyncScope();
        var bootstrap = scope.ServiceProvider.GetRequiredService<IPlatformBootstrap>();
        if (sealAuthenticators)
        {
            var count = await bootstrap.SealExistingAuthenticatorsAsync(default);
            Console.WriteLine($"Authenticator keys protected: {count}.");
            return 0;
        }
        Console.Write("Staff email: ");
        var address = Console.ReadLine()?.Trim() ?? "";
        Console.Write("Provision a new staff identity using verified mail and an authenticator? [y/N] ");
        var provision = string.Equals(Console.ReadLine(), "y", StringComparison.OrdinalIgnoreCase);
        Console.Write("Staff password: ");
        var password = ReadSecret(1024);
        var result = provision
            ? await bootstrap.ProvisionAsync(new PlatformBootstrapRequest(address, ReadName(), password, ReadAuthenticator, ReadEmailCode, Console.WriteLine), default)
            : await bootstrap.PromoteAsync(address, password, ReadCode(), default);
        Console.WriteLine(result switch
        {
            PlatformAccessResult.Success => "Super Admin initialized.",
            PlatformAccessResult.AlreadyInitialized => "Super Admin already initialized. Use the existing staff login.",
            PlatformAccessResult.EmailDeliveryFailed => "Email could not be sent. Check the sender, SMTP credentials and STARTTLS.",
            PlatformAccessResult.EmailVerificationFailed => "Email verification canceled, expired or attempt limit reached.",
            PlatformAccessResult.AuthenticatorFailed => "Authenticator verification canceled or attempt limit reached. Verify automatic device time before retrying.",
            PlatformAccessResult.AuthenticatorSetupExpired => "The five-minute authenticator setup window expired after email verification.",
            PlatformAccessResult.AuthenticatorKeyUnavailable => "The authenticator key could not be saved and read back. Check the Data Protection certificate and key ring.",
            PlatformAccessResult.IdentityRejected => "Identity creation failed. Check the password policy and use a new staff email.",
            _ => "Initialization rejected. Check the staff details and eligibility."
        });
        return result == PlatformAccessResult.Success ? 0 : 1;

        static string ReadName()
        {
            Console.Write("Display name: ");
            return Console.ReadLine()?.Trim() ?? "";
        }
    }

    private static string ReadAuthenticator(string key)
    {
        Console.WriteLine("Enter this key in your authenticator. Keep it private.");
        Console.WriteLine(key);
        var code = ReadCode();
        Console.Clear();
        return code;
    }

    private static string ReadCode()
    {
        Console.Write("Authenticator code: ");
        return ReadSecret(6);
    }

    private static string ReadEmailCode()
    {
        Console.Write("Enter the 16-character email code (visible), R to resend, or Enter to cancel: ");
        return Console.ReadLine() ?? "";
    }

    private static string ReadSecret(int maximum)
    {
        var buffer = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
                break;
            if (key.Key == ConsoleKey.Backspace && buffer.Length > 0)
                buffer.Length--;
            else if (!char.IsControl(key.KeyChar) && buffer.Length < maximum + 1)
                buffer.Append(key.KeyChar);
        }
        Console.WriteLine();
        return buffer.ToString();
    }
}
