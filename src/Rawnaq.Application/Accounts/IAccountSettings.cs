namespace Rawnaq.Application.Accounts;

public enum AccountSettingResult { Success, Invalid, Forbidden, Conflict }
public enum DeletionStatus { None, Scheduled, AwaitingPolicy }

public sealed record DeletionView(DeletionStatus Status, DateTime? ExecuteAfter)
{
    public static DeletionView None { get; } = new(DeletionStatus.None, null);
}

public enum OptionalNotification { Batch, Failure, LowCredits, Support }
public enum NotificationChannel { Email, InApp }

public sealed record NotificationPreference(OptionalNotification Event, NotificationChannel Channel, bool Enabled);
public sealed record AccountPreferences(string Name, string Locale, string Theme, IReadOnlyList<NotificationPreference> Notifications);
public sealed record PersonalSettings(string Email, bool UsesMfa, AccountPreferences Preferences, DeletionView Deletion)
{
    public IReadOnlyList<string> StaffRoles { get; init; } = [];
}
public sealed record TenantSettings(string Name, bool IsOwner, bool UsesMfa, DeletionView Deletion);

public interface IAccountSettings
{
    Task<PersonalSettings?> ReadAsync(CancellationToken cancellationToken);
    Task<bool> SaveAsync(AccountPreferences preferences, CancellationToken cancellationToken);
    Task<bool> SetThemeAsync(string theme, CancellationToken cancellationToken);
    Task<AccountSettingResult> RequestEmailAsync(string email, string password, string code, Uri landing, CancellationToken cancellationToken);
    Task<AccountSettingResult> ConfirmEmailAsync(string token, CancellationToken cancellationToken);
    Task<bool> CanCreateWorkspaceAsync(CancellationToken cancellationToken);
    Task<long?> CreateWorkspaceAsync(string name, Guid submissionId, CancellationToken cancellationToken);
    Task<TenantSettings?> ReadTenantAsync(long accountId, CancellationToken cancellationToken);
    Task<AccountSettingResult> RenameTenantAsync(long accountId, string name, CancellationToken cancellationToken);
    Task<AccountSettingResult> LeaveAsync(long accountId, CancellationToken cancellationToken);
    Task<AccountSettingResult> ChangeDeletionAsync(long? accountId, bool cancel, string password, string code, CancellationToken cancellationToken, string? expectedName = null);
}
