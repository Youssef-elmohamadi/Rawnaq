using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Extensions.Localization;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Infrastructure;
using Rawnaq.Web.Localization;

var bootstrapRequested = args.Contains("--platform-bootstrap", StringComparer.Ordinal);
var sealRequested = args.Contains("--seal-authenticators", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument is not ("--platform-bootstrap" or "--seal-authenticators")).ToArray());

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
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
                _ => "Platform.Deny"
            };
            model.Filters.Add(new AuthorizeFilter(permission));
        });
    })
    .AddDataAnnotationsLocalization(options =>
        options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResources)));

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.SetDefaultCulture(SiteLanguage.English)
        .AddSupportedCultures(SiteLanguage.English, SiteLanguage.Arabic)
        .AddSupportedUICultures(SiteLanguage.English, SiteLanguage.Arabic);
    options.RequestCultureProviders.Insert(1, new CustomRequestCultureProvider(context =>
    {
        var culture = context.User.FindFirst(IdentityAccess.LocaleClaim)?.Value;
        return Task.FromResult(culture is "en" or "ar" ? new ProviderCultureResult(culture) : null);
    }));
});

builder.Services.AddInfrastructure(provider =>
    provider.GetRequiredService<IConfiguration>().GetConnectionString("Rawnaq"));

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
    options.AddPolicy("Platform.Deny", policy => policy.RequireAssertion(_ => false));
    foreach (var permission in PlatformAccess.Permissions)
        options.AddPolicy(permission.Code, policy => policy.RequireAuthenticatedUser()
            .RequireClaim(IdentityAccess.StaffMfaClaim, "true")
            .AddRequirements(new PlatformPermissionRequirement(permission.Code)));
});
builder.Services.AddScoped<IAuthorizationHandler, PlatformPermissionHandler>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(IdentityAccess.AccountAttemptPolicy, context => AccountAttempts(context));
    options.AddPolicy(IdentityAccess.LoginAttemptPolicy, context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context) : RateLimitPartition.GetNoLimiter("login-view"));
    options.AddPolicy(IdentityAccess.PasswordAttemptPolicy, context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context, "password:")
        : RateLimitPartition.GetNoLimiter("password-view"));
    options.AddPolicy(IdentityAccess.RegistrationAttemptPolicy, context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context)
        : RateLimitPartition.GetNoLimiter("registration-view"));
    options.AddPolicy(PlatformAccess.AttemptPolicy, context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context, "platform-staff:")
        : RateLimitPartition.GetNoLimiter("platform-staff-view"));
    options.AddPolicy("MerchantTeamAttempts", context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context, "merchant-team:")
        : RateLimitPartition.GetNoLimiter("merchant-team-view"));
    options.AddPolicy("TwoFactorAttempts", context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context, "two-factor:")
        : RateLimitPartition.GetNoLimiter("two-factor-view"));
    options.AddPolicy("AccountSettingsAttempts", context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context, "account-settings:")
        : RateLimitPartition.GetNoLimiter("account-settings-view"));
    options.OnRejected = async (context, token) =>
    {
        var text = context.HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResources>>();
        await context.HttpContext.Response.WriteAsync(text["Identity.TooManyRequests"].Value, token);
    };
});

var app = builder.Build();

if (bootstrapRequested || sealRequested)
{
    Environment.ExitCode = bootstrapRequested && sealRequested ? 1 :
        await PlatformBootstrapCommand.RunAsync(app.Services, app.Configuration, sealRequested);
    return;
}

app.UseExceptionHandler("/Error");
app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; " +
        "object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseRequestLocalization();
app.UseRateLimiter();
app.UseAuthorization();
app.MapRazorPages();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

app.Run();

static RateLimitPartition<string> AccountAttempts(HttpContext context, string prefix = "") =>
    RateLimitPartition.GetFixedWindowLimiter(prefix + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) });

public partial class Program;
