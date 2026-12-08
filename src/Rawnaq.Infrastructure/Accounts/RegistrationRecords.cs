namespace Rawnaq.Infrastructure.Accounts;

internal sealed class RegistrationConsent
{
    public long UserId { get; init; }
    public string TermsVersion { get; init; } = "";
    public string PrivacyVersion { get; init; } = "";
    public DateTime AcceptedAtUtc { get; init; }
}

internal sealed class VerificationOutbox
{
    public long Id { get; private set; }
    public long UserId { get; init; }
    public DateTime RequestedAtUtc { get; init; }
    public DateTime? SentAtUtc { get; set; }
}
