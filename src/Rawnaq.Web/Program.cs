using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Rawnaq.Infrastructure;
using Rawnaq.Web.Localization;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddRazorPages()
    .AddDataAnnotationsLocalization(options =>
        options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResources)));

builder.Services.Configure<RequestLocalizationOptions>(options => options
    .SetDefaultCulture(SiteLanguage.English)
    .AddSupportedCultures(SiteLanguage.English, SiteLanguage.Arabic)
    .AddSupportedUICultures(SiteLanguage.English, SiteLanguage.Arabic));

builder.Services.AddInfrastructure(builder.Configuration.GetConnectionString("Rawnaq"));

var app = builder.Build();

app.UseExceptionHandler("/Error");
app.UseRequestLocalization();
app.UseRouting();
app.MapRazorPages();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

app.Run();

public partial class Program;
