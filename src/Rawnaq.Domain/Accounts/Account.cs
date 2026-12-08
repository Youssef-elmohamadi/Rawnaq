namespace Rawnaq.Domain.Accounts;

public sealed class Account
{
    public long Id { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;

    public void Suspend() => IsActive = false;
}
