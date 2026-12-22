using System.Globalization;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Web.Accounts;

public sealed record LegalDocuments(string TermsUrl, string TermsVersion, string PrivacyUrl, string PrivacyVersion);

public sealed class RegistrationSite(IConfiguration configuration, IWebHostEnvironment environment, IEmailService email)
{
    private bool StagingTestLegalEnabled =>
        bool.TryParse(configuration["Registration:UseStagingTestLegal"], out var enabled) && enabled;

    private string? TestDocumentVersion =>
        environment.IsEnvironment("Testing") ? "test" :
        environment.IsDevelopment() && configuration.GetValue<bool>("Registration:UseDevelopmentLegal") ? "dev-demo" :
        environment.IsStaging() && StagingTestLegalEnabled &&
        TrustedOrigin() is not null ? "staging-test-v1" : null;

    public bool TestDocumentsAvailable => TestDocumentVersion is not null;

    internal void ValidateStaging()
    {
        var origin = TrustedOrigin();
        if (origin is null)
            throw new InvalidOperationException("Rawnaq STG-ORIGIN: set Registration__PublicOrigin to the exact public HTTPS origin.");

        var allowedHosts = (configuration["AllowedHosts"] ?? "").Split(';',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!allowedHosts.Contains(origin.IdnHost, StringComparer.OrdinalIgnoreCase) ||
            allowedHosts.Any(host => Uri.CheckHostName(host) == UriHostNameType.Unknown))
            throw new InvalidOperationException("Rawnaq STG-HOSTS: list the public origin hostname and any approved aliases in AllowedHosts. Use hostnames only, without schemes, ports or wildcards.");

        if (!email.IsAvailable)
            throw new InvalidOperationException("Rawnaq STG-SMTP: configure Smtp__Host, Smtp__Port (STARTTLS), Smtp__Username, Smtp__Password and an authorized Smtp__From address.");

        if (Documents is null)
            throw new InvalidOperationException("Rawnaq STG-LEGAL: set the HTTPS terms and privacy URLs and both versions, or explicitly enable Registration__UseStagingTestLegal for test-only consent.");
    }

    internal void LogStartup(ILogger logger, string? build)
    {
        const string flag = "Registration:UseStagingTestLegal";
        const string origin = "Registration:PublicOrigin";
        var enabled = Documents is not null;
        logger.Log(enabled ? LogLevel.Information : LogLevel.Warning,
            "Rawnaq registration startup. Build={Build} EffectiveEnvironment={Environment} DotnetEnvironment={DotnetEnvironment} AspNetCoreEnvironment={AspNetCoreEnvironment} " +
            "RegistrationAvailable={RegistrationAvailable} StagingTestLegalSetting={StagingTestLegalSetting} FlagSource={FlagSource} TestDocumentsAvailable={TestDocumentsAvailable} " +
            "PublicOriginValid={PublicOriginValid} OriginSource={OriginSource} TermsUrlValid={TermsUrlValid} TermsVersionValid={TermsVersionValid} " +
            "PrivacyUrlValid={PrivacyUrlValid} PrivacyVersionValid={PrivacyVersionValid} MailSenderAvailable={MailSenderAvailable} TlsSmtpPortValid={TlsSmtpPortValid} " +
            "SmtpHostPresent={SmtpHostPresent} SmtpUsernamePresent={SmtpUsernamePresent} SmtpPasswordPresent={SmtpPasswordPresent} SmtpFromPresent={SmtpFromPresent}",
            build, SafeEnvironment(environment.EnvironmentName), SafeEnvironment(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")),
            SafeEnvironment(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")), enabled,
            configuration[flag] is null ? "Unset" : !bool.TryParse(configuration[flag], out var setting) ? "Invalid" : setting ? "Enabled" : "Disabled",
            Source(flag), TestDocumentsAvailable, TrustedOrigin() is not null, Source(origin),
            SafeDocument(configuration["Registration:TermsUrl"]), ValidVersion(configuration["Registration:TermsVersion"]),
            SafeDocument(configuration["Registration:PrivacyUrl"]), ValidVersion(configuration["Registration:PrivacyVersion"]),
            email.IsAvailable, (configuration["Smtp:Port"] is not { } port ||
                int.TryParse(port, out var number) && number is > 0 and <= 65535 and not 465),
            Present("Smtp:Host"), Present("Smtp:Username"), Present("Smtp:Password"), Present("Smtp:From"));
    }

    private bool Present(string key) => !string.IsNullOrWhiteSpace(configuration[key]);

    private string Source(string key) =>
        (configuration as IConfigurationRoot)?.Providers.Reverse().FirstOrDefault(provider => provider.TryGet(key, out _)) switch
        {
            Microsoft.Extensions.Configuration.EnvironmentVariables.EnvironmentVariablesConfigurationProvider => "Environment",
            Microsoft.Extensions.Configuration.Json.JsonConfigurationProvider => "Json",
            Microsoft.Extensions.Configuration.CommandLine.CommandLineConfigurationProvider => "CommandLine",
            null => "Unset",
            _ => "Other"
        };

    private static string SafeEnvironment(string? environmentName) => environmentName switch
    {
        "Development" or "Testing" or "Staging" or "Production" => environmentName,
        null or "" => "Unset",
        _ => "Other"
    };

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

    public Uri? PasswordResetPage(HttpRequest request, string culture) =>
        email.IsAvailable ? AccountPage(request, culture, "Password/reset") : null;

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

        if (origin is null) return null;
        return new UriBuilder(origin)
        {
            Path = request.PathBase.Add($"/Account/{page}").ToUriComponent(),
            Query = $"culture={(culture == "ar" ? "ar" : "en")}"
        }.Uri;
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
