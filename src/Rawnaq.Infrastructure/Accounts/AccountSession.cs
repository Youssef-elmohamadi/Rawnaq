namespace Rawnaq.Infrastructure.Accounts;

internal sealed class AccountSession
{
    public Guid Id { get; init; }
    public required string SecretHash { get; init; }
    public long UserId { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime LastActiveAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; init; }
    public DateTime? RevokedAtUtc { get; set; }
    public int FailedVerifications { get; set; }
    public required string Device { get; init; }
    public required string Browser { get; init; }
}
