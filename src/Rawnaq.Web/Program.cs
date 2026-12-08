using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using Rawnaq.Application.Accounts;
using Rawnaq.Web.Accounts;
using Rawnaq.Infrastructure;
using Rawnaq.Web.Localization;

var builder = WebApplication.CreateBuilder(args);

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
    })
    .AddDataAnnotationsLocalization(options =>
        options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResources)));

builder.Services.Configure<RequestLocalizationOptions>(options => options
    .SetDefaultCulture(SiteLanguage.English)
    .AddSupportedCultures(SiteLanguage.English, SiteLanguage.Arabic)
    .AddSupportedUICultures(SiteLanguage.English, SiteLanguage.Arabic));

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
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(IdentityAccess.AccountAttemptPolicy, AccountAttempts);
    options.AddPolicy(IdentityAccess.LoginAttemptPolicy, context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context) : RateLimitPartition.GetNoLimiter("login-view"));
    options.AddPolicy(IdentityAccess.RegistrationAttemptPolicy, context => HttpMethods.IsPost(context.Request.Method)
        ? AccountAttempts(context)
        : RateLimitPartition.GetNoLimiter("registration-view"));
    options.OnRejected = async (context, token) =>
    {
        var text = context.HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResources>>();
        await context.HttpContext.Response.WriteAsync(text["Identity.TooManyRequests"].Value, token);
    };
});

var app = builder.Build();

app.UseExceptionHandler("/Error");
app.UseRequestLocalization();
app.Use(async (context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; " +
        "object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

app.Run();

static RateLimitPartition<string> AccountAttempts(HttpContext context) =>
    RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) });

public partial class Program;
