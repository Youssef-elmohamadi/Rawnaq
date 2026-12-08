using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MySql.Data.MySqlClient;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class IdentityFoundationTests
{
    private const string MigrationVariable = "RAWNAQ_IDENTITY_MIGRATION_MYSQL";
    private const string RuntimeVariable = "RAWNAQ_IDENTITY_TEST_MYSQL";

    public static bool HasIsolatedConnections =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MigrationVariable)) &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RuntimeVariable));

    [Fact(Skip = "Separate migration and runtime credentials for rawnaq_identity_test are required.",
        SkipUnless = nameof(HasIsolatedConnections))]
    public async Task InitialMigrationAndIdentityPoliciesWorkOnIsolatedMySql()
    {
        var migration = ReadTestConnection(MigrationVariable);
        var runtime = ReadTestConnection(RuntimeVariable);
        Assert.NotEqual(migration.UserID, runtime.UserID);
        var cancellation = TestContext.Current.CancellationToken;

        await using var admin = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(migration.ConnectionString).Options);
        var initial = admin.Database.GetMigrations().Single(name => name.EndsWith("_InitialIdentity", StringComparison.Ordinal));
        var migrator = admin.GetService<IMigrator>();
        await migrator.MigrateAsync(initial, cancellation);
        Assert.Single(await admin.Database.GetAppliedMigrationsAsync(cancellation));
        await migrator.MigrateAsync(Migration.InitialDatabase, cancellation);
        Assert.Empty(await admin.Database.GetAppliedMigrationsAsync(cancellation));
        await migrator.MigrateAsync(initial, cancellation);
        Assert.Single(await admin.Database.GetAppliedMigrationsAsync(cancellation));
        await migrator.MigrateAsync(cancellationToken: cancellation);

        var clock = new TestClock();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString }));
            host.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.AddTransient<IStartupFilter, TestIdentityEndpoints>();
            });
        });

        long merchantId;
        long staffId;
        long firstId;
        long secondId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
            var denied = await Assert.ThrowsAsync<MySqlException>(() => database.Database.ExecuteSqlRawAsync(
                "CREATE TABLE rawnaq_runtime_ddl_probe (id INT)", cancellation));
            Assert.Equal(1142, denied.Number);
            var first = new Account();
            var second = new Account();
            database.Accounts.AddRange(first, second);
            await database.SaveChangesAsync(cancellation);
            firstId = first.Id;
            secondId = second.Id;

            var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<RawnaqUser>>();
            var password = Guid.NewGuid().ToString("N") + " " + new string('x', 100);
            var merchant = NewUser(UserKind.Merchant);
            Assert.Contains((await users.CreateAsync(merchant, "too short")).Errors, error => error.Code == "PasswordTooShort");
            Assert.True((await users.CreateAsync(merchant, password)).Succeeded);
            Assert.NotEqual(password, merchant.PasswordHash);
            Assert.False((await signIn.CheckPasswordSignInAsync(merchant, password, true)).Succeeded);
            merchant.EmailConfirmed = true;
            Assert.True((await users.UpdateAsync(merchant)).Succeeded);
            Assert.True((await signIn.CheckPasswordSignInAsync(merchant, password, true)).Succeeded);

            var lockout = NewUser(UserKind.Merchant);
            lockout.EmailConfirmed = true;
            Assert.True((await users.CreateAsync(lockout, password)).Succeeded);
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                VALUES ({first.Id}, {merchant.Id}, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                       ({second.Id}, {lockout.Id}, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6))
                """, cancellation);
            for (var attempt = 1; attempt <= 5; attempt++)
            {
                var result = await signIn.CheckPasswordSignInAsync(lockout, "incorrect password", true);
                Assert.Equal(attempt == 5, result.IsLockedOut);
            }
            Assert.InRange(lockout.LockoutEnd!.Value - DateTimeOffset.UtcNow,
                TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));

            var staff = NewUser(UserKind.Staff);
            staff.EmailConfirmed = true;
            staff.TwoFactorEnabled = true;
            Assert.True((await users.CreateAsync(staff, password)).Succeeded);
            Assert.True((await users.AddClaimAsync(staff, new Claim("amr", "mfa"))).Succeeded);
            merchantId = merchant.Id;
            staffId = staff.Id;

            await AssertRejectedRow(database, NewUser((UserKind)99), cancellation);
            await Assert.ThrowsAsync<MySqlException>(() => database.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                VALUES ({long.MaxValue}, {merchant.Id}, 5, 1, 0, 0, 1, UTC_TIMESTAMP(6))
                """, cancellation));
            var duplicate = NewUser(UserKind.Merchant);
            duplicate.NormalizedEmail = merchant.NormalizedEmail;
            await AssertRejectedRow(database, duplicate, cancellation);
        }

        using var anonymous = OpenClient();
        Assert.Equal(HttpStatusCode.Forbidden, await Status(anonymous, $"/identity-test/tenant?id={firstId}"));

        using var merchantClient = OpenClient();
        Assert.Equal(HttpStatusCode.NoContent, await Issue(merchantClient, merchantId, false));
        Assert.Equal(HttpStatusCode.NoContent, await Status(merchantClient, $"/identity-test/tenant?id={firstId}"));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(merchantClient, $"/identity-test/tenant?id={secondId}"));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(merchantClient, "/identity-test/staff"));

        using var staffNoMfa = OpenClient();
        Assert.Equal(HttpStatusCode.NoContent, await Issue(staffNoMfa, staffId, false));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(staffNoMfa, "/identity-test/staff"));
        using var staffMfa = OpenClient();
        Assert.Equal(HttpStatusCode.NoContent, await Issue(staffMfa, staffId, true));
        Assert.Equal(HttpStatusCode.NoContent, await Status(staffMfa, "/identity-test/staff"));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(staffMfa, $"/identity-test/tenant?id={firstId}"));

        clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(HttpStatusCode.NoContent, await Status(staffMfa, "/identity-test/staff"));
        clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Equal(HttpStatusCode.NoContent, await Status(staffMfa, "/identity-test/staff"));
        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(staffMfa, "/identity-test/staff"));

        using var longStaffSession = OpenClient();
        Assert.Equal(HttpStatusCode.NoContent, await Issue(longStaffSession, staffId, true));
        for (var i = 0; i < 16; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(29));
            Assert.Equal(HttpStatusCode.NoContent, await Status(longStaffSession, "/identity-test/staff"));
        }
        clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(longStaffSession, "/identity-test/staff"));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(merchantClient, $"/identity-test/tenant?id={firstId}"));

        using var revoked = OpenClient();
        using var suspended = OpenClient();
        Assert.Equal(HttpStatusCode.NoContent, await Issue(revoked, merchantId, false));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            var merchant = await users.FindByIdAsync(merchantId.ToString());
            Assert.NotNull(merchant);
            Assert.True((await users.UpdateSecurityStampAsync(merchant)).Succeeded);
        }
        Assert.Equal(HttpStatusCode.Forbidden, await Status(revoked, $"/identity-test/tenant?id={firstId}"));
        Assert.Equal(HttpStatusCode.NoContent, await Issue(suspended, merchantId, false));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
            (await database.Accounts.SingleAsync(a => a.Id == firstId, cancellation)).Suspend();
            await database.SaveChangesAsync(cancellation);
        }
        Assert.Equal(HttpStatusCode.Forbidden, await Status(suspended, $"/identity-test/tenant?id={firstId}"));
        Assert.Equal(HttpStatusCode.OK, await Status(suspended, "/Account/Settings"));

        HttpClient OpenClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        Task<HttpStatusCode> Issue(HttpClient client, long id, bool mfa) =>
            Status(client, $"/identity-test/issue?id={id}&mfa={mfa}");

        async Task<HttpStatusCode> Status(HttpClient client, string path)
        {
            using var response = await client.GetAsync(path, cancellation);
            return response.StatusCode;
        }
    }

    [Fact]
    public async Task RateLimitRejectsAttemptsWithLocalizedGenericResponse()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = "" }));
            host.ConfigureServices(services => services.AddTransient<IStartupFilter, TestIdentityEndpoints>());
        });
        using var client = factory.CreateClient();
        var cancellation = TestContext.Current.CancellationToken;

        for (var i = 0; i < 20; i++)
        {
            using var allowed = await client.GetAsync("/identity-test/rate?culture=ar", cancellation);
            Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        }

        using var response = await client.GetAsync("/identity-test/rate?culture=ar", cancellation);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("محاولات كثيرة. حاول مرة أخرى لاحقًا.", await response.Content.ReadAsStringAsync(cancellation));
    }

    private static MySqlConnectionStringBuilder ReadTestConnection(string variable)
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(variable));
        if (connection.Database != "rawnaq_identity_test" || connection.Server != "127.0.0.1" ||
            connection.Port != RegistrationDatabaseTests.IsolatedPort || string.IsNullOrEmpty(connection.UserID) ||
            connection.UserID.Equals("root", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("An isolated rawnaq_identity_test connection on loopback is required.");

        return connection;
    }

    private static RawnaqUser NewUser(UserKind kind)
    {
        var email = $"{Guid.NewGuid():N}@example.invalid";
        return new RawnaqUser
        {
            Kind = kind, Email = email, UserName = email,
            NormalizedEmail = email.ToUpperInvariant(), NormalizedUserName = email.ToUpperInvariant()
        };
    }

    private static async Task AssertRejectedRow(RawnaqDbContext database, RawnaqUser user, CancellationToken cancellation)
    {
        database.Users.Add(user);
        await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync(cancellation));
        database.Entry(user).State = EntityState.Detached;
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan duration) => now += duration;
    }

    private sealed class TestIdentityEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                if (!context.Request.Path.StartsWithSegments("/identity-test", out var route))
                {
                    await following(context);
                    return;
                }

                if (route == "/rate")
                {
                    context.SetEndpoint(new Endpoint(
                        request =>
                        {
                            request.Response.StatusCode = StatusCodes.Status204NoContent;
                            return Task.CompletedTask;
                        },
                        new EndpointMetadataCollection(new EnableRateLimitingAttribute(IdentityAccess.AccountAttemptPolicy)),
                        "Identity rate limit probe"));
                    await following(context);
                    return;
                }

                var services = context.RequestServices;
                if (route == "/issue")
                {
                    var user = await services.GetRequiredService<UserManager<RawnaqUser>>()
                        .FindByIdAsync(context.Request.Query["id"].ToString());
                    var principal = await services.GetRequiredService<IUserClaimsPrincipalFactory<RawnaqUser>>()
                        .CreateAsync(user!);
                    if (context.Request.Query["mfa"] == "True")
                        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim("amr", "mfa"));

                    await context.SignInAsync(IdentityConstants.ApplicationScheme, principal);
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                    return;
                }

                var result = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
                context.User = result.Principal ?? new ClaimsPrincipal();
                var allowed = route == "/staff"
                    ? (await services.GetRequiredService<IAuthorizationService>()
                        .AuthorizeAsync(context.User, IdentityAccess.StaffMfaPolicy)).Succeeded
                    : long.TryParse(context.Request.Query["id"], out var requested) &&
                        services.GetRequiredService<ICurrentTenant>().AccountId == requested;
                context.Response.StatusCode = allowed ? StatusCodes.Status204NoContent : StatusCodes.Status403Forbidden;
            });
            next(app);
        };
    }
}
