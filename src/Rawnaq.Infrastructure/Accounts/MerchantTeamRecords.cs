using Rawnaq.Domain.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class MerchantMembership
{
    public long AccountId { get; init; }
    public long UserId { get; init; }
    public MerchantRole Role { get; set; }
    public MerchantMembershipStatus Status { get; set; } = MerchantMembershipStatus.Active;
    public bool IsActive { get; set; } = true;
    public bool Purchase { get; set; }
    public bool Consume { get; set; }
    public long Version { get; set; } = 1;
    public DateTime JoinedAtUtc { get; set; }
}

internal sealed class MerchantInvitation
{
    public long Id { get; init; }
    public long AccountId { get; init; }
    public long IssuerId { get; set; }
    public required string Address { get; init; }
    public required string NormalizedAddress { get; init; }
    public MerchantRole Role { get; init; }
    public required string Digest { get; set; }
    public DateTime SentAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
}

internal sealed class MerchantTeamAudit
{
    public long Id { get; init; }
    public long AccountId { get; init; }
    public long ActorId { get; init; }
    public long? TargetId { get; init; }
    public long? InvitationId { get; init; }
    public required string Action { get; init; }
    public DateTime AtUtc { get; init; }
}

internal sealed class MerchantInvitationDelivery
{
    public long InvitationId { get; init; }
    public required string Digest { get; set; }
    public required string ProtectedLink { get; set; }
    public required string Locale { get; set; }
    public DateTime AvailableAtUtc { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public int Attempts { get; set; }
}
