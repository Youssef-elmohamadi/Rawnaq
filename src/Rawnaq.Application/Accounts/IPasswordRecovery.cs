namespace Rawnaq.Application.Accounts;

public interface IPasswordRecovery
{
    Task RequestAsync(string email, Uri page, CancellationToken cancellationToken);
    Task<PasswordOutcome> ResetAsync(string token, string password, CancellationToken cancellationToken);
    Task<PasswordOutcome> ChangeAsync(string current, string password, CancellationToken cancellationToken);
}

public enum PasswordOutcome { Changed, InvalidLink, InvalidCurrent, SamePassword, InvalidPassword }

public interface IRecoverySubmission
{
    Task SubmitAsync(string email, Uri page, CancellationToken cancellationToken);
}

public enum AccountEmailKind { Verification, PasswordRecovery, PasswordChanged, PlatformBootstrap, MerchantInvitation, EmailChange, EmailChanged,
    ProcessingRetentionNotice }
