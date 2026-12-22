namespace Rawnaq.Application.Accounts;

public enum LoginPortal { Merchant, Staff }
public enum LoginOutcome { Rejected, Challenge, SignedIn, StaffEnrollment }

public interface IAccountAccess
{
    Task<LoginOutcome> SignInAsync(LoginPortal portal, string email, string password, bool remember, CancellationToken cancellationToken);
    Task<bool> HasChallengeAsync(LoginPortal portal, CancellationToken cancellationToken);
    Task<bool> CompleteChallengeAsync(LoginPortal portal, string code, CancellationToken cancellationToken);
    Task<bool> StartRecoveryAsync(LoginPortal portal, string code, CancellationToken cancellationToken);
    Task SignOutAsync(CancellationToken cancellationToken);
}

public enum SessionRevocation { Unavailable, Revoked, SignedOut }

public interface IAccountSessions
{
    Task<IReadOnlyList<AccountSessionInfo>> ListAsync(CancellationToken cancellationToken);
    Task<SessionRevocation> RevokeAsync(Guid? sessionId, CancellationToken cancellationToken);
}

public sealed record AccountSessionInfo(Guid Id, DateTime CreatedAtUtc, DateTime LastActiveAtUtc,
    DateTime ExpiresAtUtc, DateTime? RevokedAtUtc, string Device, string Browser, bool IsCurrent);
