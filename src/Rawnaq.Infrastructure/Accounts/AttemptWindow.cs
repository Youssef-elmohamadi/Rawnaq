namespace Rawnaq.Infrastructure.Accounts;

internal sealed class AttemptWindow
{
    public string Digest { get; init; } = "";
    public int Attempts { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
}
