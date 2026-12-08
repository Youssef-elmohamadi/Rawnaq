namespace Rawnaq.Application.Accounts;

public static class PlatformAccess
{
    public const string SuperAdmin = "Super Admin";
    public const string Finance = "Finance";
    public const string Support = "Support";
    public const string Content = "Content Manager";
    public const string Operations = "Operations";
    public const string Home = "Platform.Home";
    public const string ManageStaff = "Platform.Staff.Manage";
    public const string ReadAudit = "Platform.Audit.Read";
    public const string AdjustCredits = "Platform.Credits.Adjust";
    public const string AttemptPolicy = "PlatformStaffAttempts";

    public static IReadOnlyList<string> Roles { get; } =
        Array.AsReadOnly(new[] { SuperAdmin, Finance, Support, Content, Operations });

    public static IReadOnlyList<PlatformPermission> Permissions { get; } = Array.AsReadOnly(new[]
    {
        new PlatformPermission(Home, false, Roles),
        new PlatformPermission(ManageStaff, true, [SuperAdmin]),
        new PlatformPermission(ReadAudit, true, [SuperAdmin]),
        new PlatformPermission(AdjustCredits, true, [SuperAdmin]),
        new PlatformPermission("Platform.Settings.Manage", true, [SuperAdmin]),
        new PlatformPermission("Platform.Payments.Evidence.Read", false, [Finance]),
        new PlatformPermission("Platform.Payments.Approve", false, [Finance]),
        new PlatformPermission("Platform.Credits.Read", false, [Finance]),
        new PlatformPermission("Platform.Packages.Read", false, [Finance]),
        new PlatformPermission("Platform.Packages.Write", false, [Finance]),
        new PlatformPermission("Platform.Coupons.Read", false, [Finance]),
        new PlatformPermission("Platform.Coupons.Write", false, [Finance]),
        new PlatformPermission("Platform.Finance.Reports.Read", false, [Finance]),
        new PlatformPermission("Platform.Finance.Reports.Export", false, [Finance]),
        new PlatformPermission("Platform.Support.Assigned.Read", false, [Support]),
        new PlatformPermission("Platform.Support.Assigned.Write", false, [Support]),
        new PlatformPermission("Platform.Support.CaseAsset.Read", false, [Support]),
        new PlatformPermission("Platform.Content.Read", false, [Content]),
        new PlatformPermission("Platform.Content.Write", false, [Content]),
        new PlatformPermission("Platform.Content.Publish", false, [Content]),
        new PlatformPermission("Platform.Jobs.Read", false, [Operations]),
        new PlatformPermission("Platform.Jobs.Retry", false, [Operations]),
        new PlatformPermission("Platform.Providers.Health.Read", false, [Operations])
    });
}

public sealed record PlatformPermission(string Code, bool SuperAdminOnly, IReadOnlyList<string> DefaultRoles);
public enum PlatformAccessResult { Success, Forbidden, Reauthenticate, Invalid, LastSuperAdmin, AlreadyInitialized }
public sealed record PlatformStaff(long Id, string Name, bool Active, bool TwoFactorEnabled, IReadOnlyList<string> Roles,
    IReadOnlyDictionary<string, bool> Overrides);
public sealed record PlatformAudit(DateTime AtUtc, long? ActorId, string EntityType, long TargetId, string Action,
    string? Before, string? After, string Reason, string CorrelationId);
public sealed record PlatformStaffChange(long TargetId, string Action, string? Value, string Reason);

public interface IPlatformStaffAccess
{
    Task<bool> AllowsAsync(string permission, CancellationToken cancellationToken);
    Task<bool> IsRecentlyVerifiedAsync(CancellationToken cancellationToken);
    Task<PlatformAccessResult> ReauthenticateAsync(string password, string code, CancellationToken cancellationToken);
    Task<IReadOnlyList<PlatformStaff>> ListStaffAsync(long after, CancellationToken cancellationToken);
    Task<IReadOnlyList<PlatformAudit>> ListAuditAsync(CancellationToken cancellationToken);
    Task<PlatformAccessResult> ChangeAsync(PlatformStaffChange change, CancellationToken cancellationToken);
    Task<string?> IssueAuthenticatorEnrollmentAsync(long targetId, CancellationToken cancellationToken);
}

public interface IPlatformBootstrap
{
    Task<PlatformAccessResult> PromoteAsync(string email, string password, string code, CancellationToken cancellationToken);
    Task<PlatformAccessResult> ProvisionAsync(PlatformBootstrapRequest request, CancellationToken cancellationToken);
    Task<int> SealExistingAuthenticatorsAsync(CancellationToken cancellationToken);
}

public sealed record PlatformBootstrapRequest(string Email, string Name, string Password,
    Func<string, string?> ReadAuthenticatorCode, Func<string?> ReadEmailCode);
