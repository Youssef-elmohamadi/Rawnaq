using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Application.Processing;
using Rawnaq.Infrastructure;
using Rawnaq.Infrastructure.Projects;
using Rawnaq.Web.Accounts;
using Rawnaq.Web.Deployment;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Processing;

var bootstrapRequested = args.Contains("--platform-bootstrap", StringComparer.Ordinal);
var sealRequested = args.Contains("--seal-authenticators", StringComparer.Ordinal);
var cleanupProjectUploads = args.Contains("--cleanup-project-uploads", StringComparer.Ordinal);
var releaseCreditHolds = args.Contains("--release-unstarted-credit-reservations", StringComparer.Ordinal);
var cleanupAiAssets = args.Contains("--cleanup-processing-assets", StringComparer.Ordinal);
const string initFlag = "--initialize-staging-db";
var initIndex = Array.IndexOf(args, initFlag);
var initializeDatabase = initIndex >= 0;
var expectedDatabase = initializeDatabase && initIndex + 1 < args.Length ? args[initIndex + 1] : null;
var builder = WebApplication.CreateBuilder(args.Where((argument, index) =>
    argument is not ("--platform-bootstrap" or "--seal-authenticators" or "--cleanup-project-uploads" or "--release-unstarted-credit-reservations" or "--cleanup-processing-assets") &&
    (!initializeDatabase || index != initIndex && index != initIndex + 1)).ToArray());
StagingConfiguration.ValidateEnvironment(builder.Environment);
if (cleanupProjectUploads && (initializeDatabase || bootstrapRequested || sealRequested))
{
    Console.Error.WriteLine("Use --cleanup-project-uploads separately from schema and identity maintenance.");
    Environment.ExitCode = 1;
    return;
}
if (releaseCreditHolds && (initializeDatabase || bootstrapRequested || sealRequested || cleanupProjectUploads))
{
    Console.Error.WriteLine("Use --release-unstarted-credit-reservations as a separate maintenance command.");
    Environment.ExitCode = 1;
    return;
}
if (cleanupAiAssets && (initializeDatabase || bootstrapRequested || sealRequested || cleanupProjectUploads || releaseCreditHolds))
{
    Console.Error.WriteLine("Use --cleanup-processing-assets as a separate maintenance command.");
    Environment.ExitCode = 1;
    return;
}
if (initializeDatabase && (!builder.Environment.IsStaging() || expectedDatabase is null ||
    expectedDatabase.StartsWith("--", StringComparison.Ordinal) || bootstrapRequested || sealRequested))
{
    Console.Error.WriteLine("Use --initialize-staging-db <database> by itself in the Staging environment.");
    Environment.ExitCode = 1;
    return;
}

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
// Request-start diagnostics run before the application can remove unsolicited query proofs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
if (!initializeDatabase)
    ConfigureDataProtection(builder.Services, builder.Configuration, builder.Environment);
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddScoped<UiText>();
builder.Services.AddScoped<RegistrationSite>();
builder.Services.AddRazorPages(options =>
    {
        options.Conventions.AuthorizeFolder("/Admin", IdentityAccess.StaffMfaPolicy);
        options.Conventions.AllowAnonymousToPage("/Admin/Login");
        options.Conventions.AllowAnonymousToPage("/Admin/Challenge");
        options.Conventions.AddFolderApplicationModelConvention("/Admin", model =>
        {
            var permission = model.ViewEnginePath switch
            {
                "/Admin/Index" => PlatformAccess.Home,
                "/Admin/Staff" => PlatformAccess.ManageStaff,
                "/Admin/Audit" => PlatformAccess.ReadAudit,
                "/Admin/AI/Index" => PlatformAccess.ReadAi,
                "/Admin/Billing/Index" => IdentityAccess.StaffMfaPolicy,
                _ => "Platform.Deny"
            };
            model.Filters.Add(new AuthorizeFilter(permission));
        });
        options.Conventions.AddFolderApplicationModelConvention("/", model =>
            model.Filters.Add(new AccountAccessGuardFilter()));
    })
    .AddDataAnnotationsLocalization(options =>
        options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResources)));

// Binding failures can contain submitted values and CLR property names. Localize at request time.
builder.Services.AddOptions<Microsoft.AspNetCore.Mvc.MvcOptions>()
    .Configure<IStringLocalizer<SharedResources>>((options, strings) =>
    {
        var messages = options.ModelBindingMessageProvider;
        string Invalid() => strings["Validation.InvalidValue"].Value;
        messages.SetAttemptedValueIsInvalidAccessor((_, _) => Invalid());
        messages.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => Invalid());
        messages.SetUnknownValueIsInvalidAccessor(_ => Invalid());
        messages.SetNonPropertyUnknownValueIsInvalidAccessor(Invalid);
        messages.SetValueMustNotBeNullAccessor(_ => Invalid());
        messages.SetValueIsInvalidAccessor(_ => Invalid());
        messages.SetMissingBindRequiredValueAccessor(_ => Invalid());
        messages.SetMissingKeyOrValueAccessor(Invalid);
        messages.SetValueMustBeANumberAccessor(_ => Invalid());
        messages.SetNonPropertyValueMustBeANumberAccessor(Invalid);
    });

builder.Services.AddOptions<ForwardedHeadersOptions>()
    .Configure<IConfiguration>((options, configuration) =>
    {
        var proxies = configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [];
        var networks = configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? [];
        options.ForwardedHeaders = proxies.Length > 0 || networks.Length > 0
            ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
            : ForwardedHeaders.None;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        options.ForwardLimit = 1;
        foreach (var proxy in proxies)
            options.KnownProxies.Add(IPAddress.Parse(proxy));
        foreach (var network in networks)
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    });

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.SetDefaultCulture(SiteLanguage.English)
        .AddSupportedCultures(SiteLanguage.English, SiteLanguage.Arabic)
        .AddSupportedUICultures(SiteLanguage.English, SiteLanguage.Arabic);
    options.RequestCultureProviders.Insert(2, new CustomRequestCultureProvider(context =>
    {
        var culture = context.User.FindFirst(IdentityAccess.LocaleClaim)?.Value;
        return Task.FromResult(culture is "en" or "ar" ? new ProviderCultureResult(culture) : null);
    }));
});

var requiresHttpsCookies = !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing");
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = requiresHttpsCookies ? "__Host-Rawnaq.Antiforgery" : "Rawnaq.Antiforgery";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = requiresHttpsCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

builder.Services.AddInfrastructure(provider =>
    provider.GetRequiredService<IConfiguration>().GetConnectionString("Rawnaq"));
if (requiresHttpsCookies && !initializeDatabase)
    builder.Services.AddTransactionalEmail();
if (builder.Environment.IsStaging() && !initializeDatabase)
{
    _ = StagingConfiguration.ConnectionDatabase(builder.Configuration);
    builder.Services.AddHttpsRedirection(options => options.HttpsPort = 443);
    if (!bootstrapRequested && !sealRequested)
        builder.Configuration["RecoveryQueue:Directory"] = ConfigureStagingRecoveryQueue(builder.Configuration, builder.Environment);
}

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentTenant, CurrentTenant>();
builder.Services.AddScoped<IdentityErrorDescriber, LocalizedIdentityErrors>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(IdentityAccess.StaffMfaPolicy, policy => policy
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireAuthenticatedUser().RequireClaim(IdentityAccess.StaffMfaClaim, "true"));
    options.AddPolicy(IdentityAccess.MerchantPolicy, policy => policy
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireAuthenticatedUser().RequireClaim(IdentityAccess.MerchantClaim, "true"));
    options.AddPolicy(IdentityAccess.ActiveMerchantPolicy, policy => policy
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireAuthenticatedUser()
        .RequireClaim(IdentityAccess.MerchantClaim, "true")
        .RequireClaim(IdentityAccess.ActiveMerchantClaim, "true"));
    options.AddPolicy("Platform.Deny", policy => policy.RequireAssertion(_ => false));
    foreach (var permission in PlatformAccess.Permissions)
        options.AddPolicy(permission.Code, policy => policy.RequireAuthenticatedUser()
            .RequireClaim(IdentityAccess.StaffMfaClaim, "true")
            .AddRequirements(new PlatformPermissionRequirement(permission.Code)));
});
builder.Services.AddScoped<IAuthorizationHandler, PlatformPermissionHandler>();


var app = builder.Build();
if (initializeDatabase)
{
    await using (app)
        Environment.ExitCode = await StagingConfiguration.InitializeAsync(app, expectedDatabase);
    return;
}
if (requiresHttpsCookies && !bootstrapRequested && !sealRequested)
{
    using var scope = app.Services.CreateScope();
    var registrationSite = scope.ServiceProvider.GetRequiredService<RegistrationSite>();
    registrationSite.LogStartup(app.Logger,
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    if (app.Environment.IsStaging())
        registrationSite.ValidateStaging();
}
if (requiresHttpsCookies)
{
    try { ValidateDataProtection(app.Services); }
    catch (UnauthorizedAccessException) when (app.Environment.IsStaging())
    {
        throw new InvalidOperationException("Rawnaq DP-KEYRING-ACCESS: verify that the IIS application identity can read and write the private key-ring directory.");
    }
    catch (CryptographicException error) when (app.Environment.IsStaging())
    {
        throw new InvalidOperationException($"Rawnaq DP-KEYRING-CRYPTO: the key-ring encryption round trip failed (0x{error.HResult:X8}). Verify the existing key ring matches the certificate and that IIS can write to it.");
    }
    if (app.Environment.IsStaging() && !string.IsNullOrWhiteSpace(app.Configuration["DataProtection:CertificatePath"]))
        app.Logger.LogInformation("Staging Data Protection PFX loaded with {KeyStorageFlags} and encrypted key-ring probe passed. Build {Build}.",
            HostedDataProtectionCertificate.ImportFlags,
            typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
}

if (bootstrapRequested || sealRequested)
{
    Environment.ExitCode = bootstrapRequested && sealRequested ? 1 :
        await PlatformBootstrapCommand.RunAsync(app.Services, app.Configuration, sealRequested);
    return;
}
if (cleanupProjectUploads)
{
    var removed = await CatalogUploadMaintenance.CleanupAsync(app.Services);
    app.Logger.LogInformation("Cleaned {Count} abandoned project uploads.", removed);
    return;
}
if (releaseCreditHolds)
{
    await using var scope = app.Services.CreateAsyncScope();
    var released = await scope.ServiceProvider.GetRequiredService<IProcessingCredits>().ReleaseAbandonedAsync(CancellationToken.None);
    app.Logger.LogInformation("Released {Count} expired unstarted credit reservations.", released);
    return;
}
if (cleanupAiAssets)
{
    await using var scope = app.Services.CreateAsyncScope();
    var removed = await scope.ServiceProvider.GetRequiredService<IProcessingMaintenance>().CleanupAsync(CancellationToken.None);
    app.Logger.LogInformation("Cleaned {Count} expired processing assets.", removed);
    return;
}

app.UseForwardedHeaders();
app.Use((context, next) =>
{
    Rawnaq.Web.Presentation.NavigationUrls.RemoveProofs(context.Request);
    return next(context);
});
app.UseExceptionHandler("/Error");
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
    app.UseHsts();
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; " +
        "object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = context.Request.Path.StartsWithSegments("/Account") ||
        context.Request.Path.StartsWithSegments("/Admin") ? "no-referrer" : "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    headers["Cross-Origin-Opener-Policy"] = "same-origin";
    headers["Cross-Origin-Resource-Policy"] = "same-origin";
    if (app.Environment.IsStaging())
        headers["X-Robots-Tag"] = "noindex, nofollow, noarchive";
    await next();
});
if (app.Environment.IsStaging())
    app.UseHttpsRedirection();
app.UseWhen(context => context.Request.Headers.Accept.Any(value =>
    value?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true), html =>
    html.UseStatusCodePagesWithReExecute("/Error"));
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseRequestLocalization();
app.Use(async (context, next) =>
{
    var selected = context.Request.Query["culture"].ToString();
    if (selected is "ar" or "en")
    {
        var value = CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(selected));
        if (context.Request.Cookies[CookieRequestCultureProvider.DefaultCookieName] != value)
            context.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName, value, new CookieOptions
            {
                HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax,
                Path = "/", IsEssential = true, MaxAge = TimeSpan.FromDays(365)
            });
    }
    await next();
});
app.Use(async (context, next) =>
{
    var policy = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
    if (HttpMethods.IsPost(context.Request.Method) || policy == IdentityAccess.AccountAttemptPolicy)
    {
        var identity = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var authenticatedAccount = context.User.Identity?.IsAuthenticated == true && !string.IsNullOrEmpty(identity) &&
            (context.Request.Path.StartsWithSegments("/Account") || context.Request.Path.StartsWithSegments("/Admin"));
        if (policy is not null || authenticatedAccount)
        {
            var limit = context.RequestServices.GetRequiredService<ISharedAttemptLimit>();
            var ip = context.Connection.RemoteIpAddress;
            var source = (ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4() : ip)?.ToString() ?? "unknown";
            var period = TimeSpan.FromMinutes(1);
            var sourcePolicy = policy is IdentityAccess.LoginAttemptPolicy or IdentityAccess.RegistrationAttemptPolicy
                ? IdentityAccess.AccountAttemptPolicy : policy;
            var sourceLimit = sourcePolicy == WorkerEndpoints.RatePolicy ? 180 : 20;
            if ((sourcePolicy is not null && !await limit.AllowAsync($"http-source:{sourcePolicy}:{source}", sourceLimit, period, context.RequestAborted)) ||
                (authenticatedAccount && !await limit.AllowAsync($"http-identity:{identity}", 15, period, context.RequestAborted)))
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.Response.Headers.RetryAfter = "60";
                if (!context.Request.Headers.Accept.Any(value => value?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true))
                {
                    var text = context.RequestServices.GetRequiredService<IStringLocalizer<SharedResources>>();
                    await context.Response.WriteAsync(text["Identity.TooManyRequests"].Value, context.RequestAborted);
                }
                return;
            }
        }
    }
    await next();
});
app.UseAuthorization();
if (app.Environment.IsStaging())
    app.MapGet("/robots.txt", () => Results.Text("User-agent: *\nDisallow: /\n"));
app.MapRazorPages();
app.MapWorkerEndpoints();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

app.Run();

static string ConfigureStagingRecoveryQueue(IConfiguration configuration, IWebHostEnvironment environment)
{
    var directory = configuration["RecoveryQueue:Directory"];
    if (string.IsNullOrWhiteSpace(directory))
        throw new InvalidOperationException("Rawnaq STG-QUEUE: set RecoveryQueue__Directory to a persistent private directory.");

    try
    {
        var path = Path.GetFullPath(directory, environment.ContentRootPath);
        if (IsInsideDirectory(path, environment.ContentRootPath) ||
            (!string.IsNullOrEmpty(environment.WebRootPath) && IsInsideDirectory(path, environment.WebRootPath)))
            throw new InvalidOperationException("Rawnaq STG-QUEUE: set RecoveryQueue__Directory outside the application and web roots.");

        Directory.CreateDirectory(path);
        using var probe = new FileStream(Path.Combine(path, $".rawnaq-probe-{Guid.NewGuid():N}"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        probe.WriteByte(0);
        return path;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
    {
        throw new InvalidOperationException(
            "Rawnaq STG-QUEUE: check RecoveryQueue__Directory and grant the IIS application identity read, write and delete access.");
    }
}

static void ConfigureDataProtection(IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
{
    var dp = services.AddDataProtection();
    var keysDirectory = configuration["DataProtection:KeysDirectory"];
    var certPath = configuration["DataProtection:CertificatePath"];
    var certPassword = configuration["DataProtection:CertificatePassword"];
    var certThumbprint = configuration["DataProtection:CertificateThumbprint"];
    var useDpapi = configuration.GetValue<bool>("DataProtection:ProtectWithDpapi");
    var requiresHardenedKeys = !environment.IsDevelopment() && !environment.IsEnvironment("Testing");
    if (requiresHardenedKeys)
        dp.SetApplicationName(environment.IsStaging() ? "Rawnaq.Staging" : "Rawnaq");

    if (string.IsNullOrWhiteSpace(keysDirectory))
    {
        if (requiresHardenedKeys)
            throw new InvalidOperationException("DataProtection:KeysDirectory must be configured outside Development and Testing.");
        return;
    }

    var fullKeysPath = Path.GetFullPath(keysDirectory, environment.ContentRootPath);
    if (IsInsideDirectory(fullKeysPath, environment.ContentRootPath) ||
        (!string.IsNullOrEmpty(environment.WebRootPath) && IsInsideDirectory(fullKeysPath, environment.WebRootPath)))
        throw new InvalidOperationException("DataProtection:KeysDirectory must reside outside the application content and web root.");

    try { Directory.CreateDirectory(fullKeysPath); }
    catch (UnauthorizedAccessException) when (environment.IsStaging())
    {
        throw new InvalidOperationException("Rawnaq DP-KEYRING-ACCESS: the IIS application identity cannot create or access the configured key-ring directory.");
    }
    dp.PersistKeysToFileSystem(new DirectoryInfo(fullKeysPath));

    if (!string.IsNullOrWhiteSpace(certPath))
    {
        var fullCertPath = Path.GetFullPath(certPath, environment.ContentRootPath);
        if (requiresHardenedKeys && (IsInsideDirectory(fullCertPath, environment.ContentRootPath) ||
            (!string.IsNullOrEmpty(environment.WebRootPath) && IsInsideDirectory(fullCertPath, environment.WebRootPath))))
            throw new InvalidOperationException("The hosted Data Protection certificate must reside outside the application content and web root.");
        var cert = requiresHardenedKeys
            ? HostedDataProtectionCertificate.Load(fullCertPath, certPassword)
            : X509CertificateLoader.LoadPkcs12FromFile(fullCertPath, certPassword);
        if (!cert.HasPrivateKey)
            throw new InvalidOperationException("The Data Protection certificate must have a private key.");
        dp.ProtectKeysWithCertificate(cert);
    }
    else if (!string.IsNullOrWhiteSpace(certThumbprint))
    {
        dp.ProtectKeysWithCertificate(certThumbprint);
    }
    else if (useDpapi && !requiresHardenedKeys)
    {
        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("DataProtection:ProtectWithDpapi is supported on Windows hosts only.");
        dp.ProtectKeysWithDpapi(protectToLocalMachine: true);
    }
    else if (requiresHardenedKeys)
    {
        throw new InvalidOperationException("Configure a shared Data Protection certificate via CertificatePath or CertificateThumbprint outside Development and Testing.");
    }
}

static void ValidateDataProtection(IServiceProvider services)
{
    var repository = services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository
        ?? throw new InvalidOperationException("Persistent Data Protection storage is required.");
    XNamespace dataProtection = "http://schemas.asp.net/2015/03/dataProtection";
    if (repository.GetAllElements().Any(element => element.Name == "key" &&
        !element.Descendants(dataProtection + "encryptedSecret").Any()))
        throw new InvalidOperationException("The Data Protection key ring contains unencrypted keys.");

    var protector = services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Rawnaq.StartupCheck");
    _ = protector.Unprotect(protector.Protect("startup"));
}

static bool IsInsideDirectory(string candidate, string root)
{
    var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    var normalizedCandidate = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    return normalizedCandidate.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
        normalizedCandidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}

public partial class Program;
