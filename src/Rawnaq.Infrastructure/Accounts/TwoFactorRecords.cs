namespace Rawnaq.Infrastructure.Accounts;

internal sealed class TwoFactorProof
{
    public long UserId { get; init; }
    public required string Digest { get; init; }
    public DateTime AcceptedAtUtc { get; set; }
}

internal sealed class TwoFactorRecoveryCode
{
    public long UserId { get; init; }
    public required string Digest { get; init; }
}

internal sealed class StaffAuthenticatorEnrollment
{
    public long UserId { get; init; }
    public required string Digest { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}

internal sealed class TwoFactorAudit
{
    public long Id { get; init; }
    public long UserId { get; init; }
    public long ActorId { get; init; }
    public required string Action { get; init; }
    public DateTime AtUtc { get; init; }
}
