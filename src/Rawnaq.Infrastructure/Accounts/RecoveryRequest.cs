namespace Rawnaq.Infrastructure.Accounts;

internal sealed class RecoveryRequest
{
    public long Id { get; init; }
    public long UserId { get; init; }
    public required string Digest { get; init; }
    public required string SecurityStamp { get; init; }
    public DateTime RequestedAtUtc { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
    public DateTime? ClosedAtUtc { get; set; }
}
