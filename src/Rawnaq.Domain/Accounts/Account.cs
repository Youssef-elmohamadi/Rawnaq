namespace Rawnaq.Domain.Accounts;

public sealed class Account
{
    public long Id { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;
    public string DisplayName { get; private set; } = "";

    public void Suspend() => IsActive = false;
    public void Rename(string name) => DisplayName = name;
}
