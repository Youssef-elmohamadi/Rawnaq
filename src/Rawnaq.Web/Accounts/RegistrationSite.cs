using System.Globalization;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Accounts;

public sealed record LegalDocuments(string TermsUrl, string TermsVersion, string PrivacyUrl, string PrivacyVersion);

public sealed class RegistrationSite(IConfiguration configuration, IWebHostEnvironment environment, IEmailService email)
{
    private string? TestDocumentVersion =>
        environment.IsEnvironment("Testing") ? "test" :
        environment.IsDevelopment() && configuration.GetValue<bool>("Registration:UseDevelopmentLegal") ? "dev-demo" :
        environment.IsStaging() && configuration.GetValue<bool>("Registration:UseStagingTestLegal") &&
        TrustedOrigin() is not null ? "staging-test-v1" : null;

    public bool TestDocumentsAvailable => TestDocumentVersion is not null;

    public LegalDocuments? Documents
    {
        get
        {
            if (!email.IsAvailable)
                return null;
            if (TestDocumentVersion is { } version)
            {
                var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en";
                return new($"/Account/TestLegal?document=terms&culture={culture}", $"{version}-terms",
                    $"/Account/TestLegal?document=privacy&culture={culture}", $"{version}-privacy");
            }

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
