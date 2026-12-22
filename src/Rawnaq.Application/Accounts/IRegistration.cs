namespace Rawnaq.Application.Accounts;

public sealed record MerchantRegistration(string Name, string Email, string Password, string Locale,
    string TermsVersion, string PrivacyVersion);

public enum RegistrationOutcome { Accepted, InvalidName, InvalidEmail, InvalidPassword, Unavailable }

public interface IRegistration
{
    Task<RegistrationOutcome> RegisterAsync(MerchantRegistration request, Uri confirmationPage, CancellationToken cancellationToken);
    Task ResendAsync(string email, Uri confirmationPage, CancellationToken cancellationToken);
    Task<bool> ConfirmAsync(long userId, string token, CancellationToken cancellationToken);
}

public sealed record VerificationEmail(string Address, string Locale, Uri? ConfirmationLink,
    AccountEmailKind Kind = AccountEmailKind.Verification, string? VerificationCode = null, string? DeliveryKey = null, long? VerificationRequestId = null,
    Guid? ProcessingJob = null, int? RetentionDays = null);

public interface IEmailService
{
    bool IsAvailable { get; }
    Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken);
}
