using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class RecoverySpool(IDataProtectionProvider protection, IHostEnvironment environment,
    Microsoft.Extensions.Configuration.IConfiguration configuration,
    IServiceScopeFactory scopes, TimeProvider time, ILogger<RecoverySpool> logger) : BackgroundService, IRecoverySubmission
{
    private readonly ITimeLimitedDataProtector tickets = protection.CreateProtector("Rawnaq.RecoverySpool.v1").ToTimeLimitedDataProtector();
    private readonly string directory = environment.IsStaging() && configuration["RecoveryQueue:Directory"] is { Length: > 0 } stagingDirectory
        ? stagingDirectory : (environment.IsEnvironment("Testing") || environment.IsDevelopment()) &&
        configuration["RecoveryQueue:TestDirectory"] is { Length: > 0 } testDirectory ? testDirectory :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rawnaq", "RecoveryQueue",
            environment.IsEnvironment("Testing") ? $"Test-{Guid.NewGuid():N}" : environment.EnvironmentName);

    public async Task SubmitAsync(string email, Uri page, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{time.GetUtcNow().UtcTicks:D19}-{Guid.NewGuid():N}");
        try
        {
            var payload = tickets.Protect(JsonSerializer.Serialize(new Submission(email, page,
                Convert.ToHexString(RandomNumberGenerator.GetBytes(32)))), TimeSpan.FromMinutes(30));
            await File.WriteAllTextAsync(path + ".tmp", payload, cancellationToken);
            File.Move(path + ".tmp", path + ".job");
        }
        finally
        {
            File.Delete(path + ".tmp");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!Directory.Exists(directory))
                continue;

            // One dispatcher per directory, including across local app restarts or overlapping instances.
            try
            {
                using var lease = new FileStream(Path.Combine(directory, "dispatch.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                foreach (var path in Directory.EnumerateFiles(directory, "*.job").Order().Take(32))
                    await DispatchAsync(path, stoppingToken);
            }
            catch (IOException)
            {
                // An overlapping dispatcher or transient storage failure leaves jobs available for the next tick.
            }
        }
    }

    private async Task DispatchAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var ciphertext = await File.ReadAllTextAsync(path, cancellationToken);
            var submission = JsonSerializer.Deserialize<Submission>(tickets.Unprotect(ciphertext))!;
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PasswordRecovery>()
                .ProcessAsync(submission.Email, submission.Page, submission.Token, true, cancellationToken);
            File.Delete(path);
        }
        catch (CryptographicException)
        {
            File.Delete(path); // Expired or unreadable tickets cannot be delivered.
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Password recovery dispatch failed; the queued request will be retried.");
        }
    }

    private sealed record Submission(string Email, Uri Page, string Token);
}
