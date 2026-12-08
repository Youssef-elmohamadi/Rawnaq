using System.Data.Common;
using System.Text;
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
            ? await bootstrap.ProvisionAsync(new PlatformBootstrapRequest(address, ReadName(), password, ReadAuthenticator, ReadEmailCode), default)
            : await bootstrap.PromoteAsync(address, password, ReadCode(), default);
        Console.WriteLine(result == PlatformAccessResult.Success ? "Super Admin initialized." : "Super Admin initialization rejected.");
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
        Console.Write("Code received at the staff email address: ");
        return ReadSecret(16);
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
