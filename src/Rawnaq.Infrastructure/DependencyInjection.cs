using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Application.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Infrastructure.Stores;
using Rawnaq.Application.Stores;
using Rawnaq.Application.Storage;
using Rawnaq.Infrastructure.Storage;
using Rawnaq.Application.Projects;
using Rawnaq.Infrastructure.Projects;

namespace Rawnaq.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddTransactionalEmail(this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IEmailService, SmtpVerificationEmail>());
        return services;
    }

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string? connectionString)
        => services.AddInfrastructure(_ => connectionString);

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, Func<IServiceProvider, string?> getConnectionString)
    {
        services.AddDbContext<RawnaqDbContext>((provider, options) =>
        {
            var configuration = provider.GetService<IConfiguration>();
            var engine = DatabaseProvider.Parse(configuration?["Database:Engine"], configuration?["Database:Provider"]);
            DatabaseProvider.Configure(options, getConnectionString(provider), engine);
        });
        services.TryAddSingleton(TimeProvider.System);
        services.AddIdentity<RawnaqUser, IdentityRole<long>>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.SignIn.RequireConfirmedEmail = true;
            options.Tokens.EmailConfirmationTokenProvider = "RawnaqEmail";
            options.Password.RequiredLength = 12;
            options.Password.RequireDigit = false;
            options.Password.RequireLowercase = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequiredUniqueChars = 1;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        })
        .AddEntityFrameworkStores<RawnaqDbContext>()
        .AddClaimsPrincipalFactory<RawnaqClaimsPrincipalFactory>()
        .AddDefaultTokenProviders()
        .AddTokenProvider<EmailConfirmationTokens>("RawnaqEmail");
        services.AddScoped<ProtectedIdentityStore>();
        services.Replace(ServiceDescriptor.Scoped<IUserStore<RawnaqUser>>(provider =>
            provider.GetRequiredService<ProtectedIdentityStore>()));

        services.TryAddScoped<IRegistration, Registration>();
        services.TryAddSingleton<IEmailService, LocalVerificationEmail>();
        services.AddSingleton<IdentityAttemptThrottle>();
        services.AddSingleton<ISharedAttemptLimit>(provider => provider.GetRequiredService<IdentityAttemptThrottle>());
        services.AddScoped<IAccountAccess, AccountAccess>();
        services.AddScoped<TwoFactorProofs>();
        services.AddScoped<SensitiveVerificationGate>();
        services.AddScoped<ITwoFactor, TwoFactorAccess>();
        services.AddScoped<IAccountSettings, AccountSettings>();
        services.AddScoped<AccountEmailDispatcher>();
        services.AddHostedService<AccountEmailWorker>();
        services.AddScoped<IAccountSessions, AccountSessions>();
        services.AddScoped<MerchantTeam>();
        services.AddScoped<IMerchantTeam>(provider => provider.GetRequiredService<MerchantTeam>());
        services.TryAddSingleton<IFileStorage, PrivateFileStorage>();
        services.AddScoped<IStores, StoreService>();
        services.AddScoped<IProjects, ProjectService>();
        services.AddScoped<Rawnaq.Infrastructure.Projects.ProjectBillingCatalog>();
        services.AddScoped<Rawnaq.Infrastructure.Billing.BillingOperations>();
        services.AddScoped<Rawnaq.Application.Billing.IMerchantBilling>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Billing.BillingOperations>());
        services.AddScoped<Rawnaq.Application.Billing.IFinanceAdministration>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Billing.BillingOperations>());
        services.AddScoped<Rawnaq.Application.Billing.IProcessingCredits>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Billing.BillingOperations>());
        services.AddScoped<Rawnaq.Infrastructure.Projects.ProcessingCatalog>();
        services.AddSingleton<Rawnaq.Infrastructure.Processing.GeminiAdapter>();
        services.AddSingleton<Rawnaq.Infrastructure.Processing.ProviderGateway>();
        services.AddSingleton<Rawnaq.Infrastructure.Processing.GeminiHealth>();
        services.AddHostedService<Rawnaq.Infrastructure.Processing.GeminiDispatcher>();
        services.AddScoped<Rawnaq.Application.Billing.IPriceReadiness>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Billing.BillingOperations>());
        services.AddScoped<Rawnaq.Application.Processing.IAiDashboard>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Processing.ProcessingService>());
        services.AddScoped<Rawnaq.Infrastructure.Processing.ProcessingRetentionNotices>();
        services.AddScoped<Rawnaq.Infrastructure.Processing.ProcessingService>();
        services.AddScoped<Rawnaq.Application.Processing.IProcessingOrchestrator>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Processing.ProcessingService>());
        services.AddScoped<Rawnaq.Application.Processing.IProcessingQueue>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Processing.ProcessingService>());
        services.AddScoped<Rawnaq.Application.Processing.IProcessingAdministration>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Processing.ProcessingService>());
        services.AddScoped<Rawnaq.Application.Processing.IProcessingMaintenance>(provider => provider.GetRequiredService<Rawnaq.Infrastructure.Processing.ProcessingService>());
        services.AddScoped<CatalogUploadCleanup>();
        services.AddScoped<MerchantInvitationDispatcher>();
        services.AddHostedService<MerchantInvitationWorker>();
        services.AddScoped<PlatformStaffAccess>();
        services.AddScoped<IPlatformStaffAccess>(provider => provider.GetRequiredService<PlatformStaffAccess>());
        services.AddScoped<IPlatformBootstrap>(provider => provider.GetRequiredService<PlatformStaffAccess>());
        services.AddScoped<PasswordRecovery>();
        services.AddScoped<IPasswordRecovery>(provider => provider.GetRequiredService<PasswordRecovery>());
        services.AddSingleton<RecoverySpool>();
        services.AddSingleton<IRecoverySubmission>(provider => provider.GetRequiredService<RecoverySpool>());
        services.AddHostedService(provider => provider.GetRequiredService<RecoverySpool>());
        services.AddHttpContextAccessor();
        services.AddAuthentication().AddCookie(AccountAccess.ChallengeScheme, options =>
        {
            options.Cookie.Name = "__Host-Rawnaq.Mfa";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            options.SlidingExpiration = false;
        });
        services.AddOptions<CookieAuthenticationOptions>(AccountAccess.ChallengeScheme)
            .Configure<TimeProvider>((options, time) => options.TimeProvider = time);

        services.AddScoped<IdentitySessionEvents>();
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<TimeProvider>((options, time) => options.TimeProvider = time);
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "__Host-Rawnaq.Identity";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/AccessDenied";
            options.EventsType = typeof(IdentitySessionEvents);
        });

        services.AddHealthChecks()
            .AddCheck<MySqlReadinessCheck>("mysql", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
        services.AddScoped<StagingDatabaseInitializer>();

        return services;
    }
}
