using Rawnaq.Application.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class UserNotificationPreference
{
    public long UserId { get; init; }
    public OptionalNotification Event { get; init; }
    public NotificationChannel Channel { get; init; }
    public bool Enabled { get; set; }
}

internal sealed class EmailChangeRequest
{
    public long UserId { get; init; }
    public string Address { get; set; } = "";
    public string Digest { get; set; } = "";
    public string SecurityStamp { get; set; } = "";
    public DateTime RequestedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}

internal sealed class AccountDeletionRequest
{
    public string Target { get; init; } = "";
    public long RequestedBy { get; init; }
    public DateTime RequestedAtUtc { get; init; }
    public DateTime ExecuteAfterUtc { get; init; }
}

internal sealed class AccountEmailDelivery
{
    public string Id { get; init; } = "";
    public string ProtectedPayload { get; init; } = "";
    public string? RequestDigest { get; init; }
    public int Attempts { get; set; }
    public DateTime AvailableAtUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
}
