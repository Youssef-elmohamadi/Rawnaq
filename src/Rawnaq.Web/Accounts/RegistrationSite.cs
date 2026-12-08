using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Accounts;

public sealed record LegalDocuments(string TermsUrl, string TermsVersion, string PrivacyUrl, string PrivacyVersion);

public sealed class RegistrationSite(IConfiguration configuration, IWebHostEnvironment environment, IEmailService email)
{
    public LegalDocuments? Documents
    {
        get
        {
            if (!email.IsAvailable)
                return null;
            if (environment.IsEnvironment("Testing"))
                return new("/Account/TestLegal?document=terms", "test-terms", "/Account/TestLegal?document=privacy", "test-privacy");
            if (environment.IsDevelopment() && configuration.GetValue<bool>("Registration:UseDevelopmentLegal"))
                return new("/Account/TestLegal?document=terms", "dev-demo-terms", "/Account/TestLegal?document=privacy", "dev-demo-privacy");

            var termsUrl = configuration["Registration:TermsUrl"];
            var privacyUrl = configuration["Registration:PrivacyUrl"];
            var termsVersion = configuration["Registration:TermsVersion"];
            var privacyVersion = configuration["Registration:PrivacyVersion"];
            return SafeDocument(termsUrl) && SafeDocument(privacyUrl) && ValidVersion(termsVersion) &&
                ValidVersion(privacyVersion) && TrustedOrigin() is not null
                ? new(termsUrl!, termsVersion!, privacyUrl!, privacyVersion!) : null;
        }
    }

    public Uri? ConfirmationPage(HttpRequest request, string culture) => AccountPage(request, culture, "Confirm");

    public Uri? EmailChangePage(HttpRequest request, string culture) =>
        email.IsAvailable ? AccountPage(request, culture, "ConfirmEmailChange") : null;

    public Uri? InvitationPage(HttpRequest request, string culture) =>
        email.IsAvailable ? AccountPage(request, culture, "AcceptTeamInvitation") : null;

    private Uri? AccountPage(HttpRequest request, string culture, string page)
    {
        var origin = TrustedOrigin();
        if (origin is null && (environment.IsDevelopment() || environment.IsEnvironment("Testing")) &&
            request.Host.Host is "localhost" or "127.0.0.1")
            Uri.TryCreate($"{request.Scheme}://{request.Host.Value}/", UriKind.Absolute, out origin);

        return origin is null ? null : new Uri(origin, $"Account/{page}?culture={(culture == "ar" ? "ar" : "en")}");
    }

    private Uri? TrustedOrigin()
    {
        return Uri.TryCreate(configuration["Registration:PublicOrigin"], UriKind.Absolute, out var origin) &&
            origin.Scheme == Uri.UriSchemeHttps && origin.AbsolutePath == "/" &&
            origin.Query.Length == 0 && origin.Fragment.Length == 0 && origin.UserInfo.Length == 0
            ? origin : null;
    }

    private static bool SafeDocument(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps && link.UserInfo.Length == 0;

    private static bool ValidVersion(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 64;
}
