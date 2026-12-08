namespace Rawnaq.Infrastructure.Accounts;

internal sealed class PlatformSessionVerification
{
    public Guid SessionId { get; init; }
    public DateTime VerifiedAtUtc { get; set; }
}

internal sealed class PlatformPermissionRecord
{
    public required string Code { get; init; }
}

internal sealed class PlatformRolePermission
{
    public long RoleId { get; init; }
    public required string Code { get; init; }
}

internal sealed class PlatformUserPermission
{
    public long UserId { get; init; }
    public required string Code { get; init; }
    public bool Allowed { get; set; }
}

internal sealed class PlatformAccessGuard
{
    public int Id { get; init; }
    public bool Initialized { get; set; }
}

internal sealed class PlatformAuditRecord
{
    public long Id { get; init; }
    public DateTime AtUtc { get; init; }
    public long? ActorId { get; init; }
    public string EntityType { get; init; } = "User";
    public long TargetId { get; init; }
    public required string Action { get; init; }
    public string? Before { get; init; }
    public string? After { get; init; }
    public required string Reason { get; init; }
    public required string CorrelationId { get; init; }
}
