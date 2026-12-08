namespace Rawnaq.Application.Accounts;

public interface ITwoFactor
{
    Task<TwoFactorStatus?> StatusAsync(CancellationToken cancellationToken);
    Task<bool> StartAsync(string password, string enrollmentCode, CancellationToken cancellationToken);
    Task<TwoFactorSetup?> SetupAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<string>?> FinishAsync(string code, CancellationToken cancellationToken);
    Task<IReadOnlyList<string>?> RegenerateAsync(string password, string code, CancellationToken cancellationToken);
    Task<bool> DisableAsync(string password, string code, CancellationToken cancellationToken);
}

public sealed record TwoFactorStatus(bool Enabled, bool Staff, bool Restricted, bool RequiresEnrollmentCode, int RecoveryCodes);
public sealed record TwoFactorSetup(string Key, string Address);
