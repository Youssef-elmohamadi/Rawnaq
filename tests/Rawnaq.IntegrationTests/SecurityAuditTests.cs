using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using static Rawnaq.IntegrationTests.RegistrationDatabaseTests;

namespace Rawnaq.IntegrationTests;

public sealed class SecurityHardeningHttpTests
{
    [Fact]
    public async Task ProductionDataProtectionFailsClosedAndPersistsAcrossRestart()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var dpRoot = Path.Combine(Path.GetTempPath(), "rawnaq-sec-dp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dpRoot);
        var keysDir = Path.Combine(dpRoot, "keys");
        var pfxPath = Path.Combine(dpRoot, "dp.pfx");
        var pfxPassword = Guid.NewGuid().ToString("N");
        var contentDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Rawnaq.Web"));

        using (var rsa = RSA.Create(2048))
        {
            var req = new CertificateRequest("CN=RawnaqSecurityTestDP", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            await File.WriteAllBytesAsync(pfxPath, cert.Export(X509ContentType.Pfx, pfxPassword), cancellation);
        }

        try
        {
            AssertProductionStartupFails(_ => { });
            AssertProductionStartupFails(host => host.UseSetting("DataProtection:KeysDirectory", keysDir));
            AssertProductionStartupFails(host =>
            {
                host.UseSetting("DataProtection:KeysDirectory", keysDir);
                host.UseSetting("DataProtection:ProtectWithDpapi", "true");
            });
            AssertProductionStartupFails(host =>
            {
                host.UseSetting("DataProtection:KeysDirectory", Path.Combine(contentDir, "obj", "dp-invalid"));
                host.UseSetting("DataProtection:CertificatePath", pfxPath);
                host.UseSetting("DataProtection:CertificatePassword", pfxPassword);
            });
            AssertProductionStartupFails(host =>
            {
                host.UseSetting("DataProtection:KeysDirectory", Path.Combine(contentDir, "wwwroot", "dp-invalid"));
                host.UseSetting("DataProtection:CertificatePath", pfxPath);
                host.UseSetting("DataProtection:CertificatePassword", pfxPassword);
            });

            string protectedSecret;
            using (var app1 = CreateProductionHost())
            {
                using var client1 = app1.CreateClient(new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://rawnaq.example.com"),
                    AllowAutoRedirect = false
                });
                using var home = await client1.GetAsync("/?culture=en", cancellation);
                Assert.Equal(HttpStatusCode.OK, home.StatusCode);
                AssertSecurityHeaders(home, expectStrictNoReferrer: false, expectHsts: true);
                var setCookie = string.Join("\n", home.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : []);
                Assert.Contains("__Host-Rawnaq.Antiforgery=", setCookie, StringComparison.Ordinal);
                Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);

                using var login = await client1.GetAsync("/Account/Login?culture=en", cancellation);
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                AssertSecurityHeaders(login, expectStrictNoReferrer: true, expectHsts: true);

                foreach (var devOnlyRoute in new[] { "/Development/Navigation", "/DesignSystem", "/Account/Register", "/Account/TestLegal" })
                {
                    using var blocked = await client1.GetAsync(devOnlyRoute, cancellation);
                    Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
                }

                var protector1 = app1.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Rawnaq.SecurityTest");
                protectedSecret = protector1.Protect("totp-seed-sensitive-payload");
            }

            var keyFiles = Directory.GetFiles(keysDir, "key-*.xml");
            Assert.NotEmpty(keyFiles);
            var keyXml = await File.ReadAllTextAsync(keyFiles[0], cancellation);
            Assert.Contains("EncryptedSecret", keyXml, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("unencryptedKey", keyXml, StringComparison.OrdinalIgnoreCase);

            using (var app2 = CreateProductionHost())
            {
                _ = app2.Services;
                var protector2 = app2.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Rawnaq.SecurityTest");
                Assert.Equal("totp-seed-sensitive-payload", protector2.Unprotect(protectedSecret));
            }

            var plaintextDir = Directory.CreateDirectory(Path.Combine(dpRoot, "plaintext"));
            var plaintextProtector = DataProtectionProvider.Create(plaintextDir).CreateProtector("TestOnly");
            _ = plaintextProtector.Protect("fixture");
            AssertProductionStartupFails(host =>
            {
                host.UseSetting("DataProtection:KeysDirectory", plaintextDir.FullName);
                host.UseSetting("DataProtection:CertificatePath", pfxPath);
                host.UseSetting("DataProtection:CertificatePassword", pfxPassword);
            });
        }
        finally
        {
            if (Directory.Exists(dpRoot))
                Directory.Delete(dpRoot, recursive: true);
        }

        WebApplicationFactory<Program> CreateProductionHost() =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            {
                host.UseEnvironment("Production");
                host.UseSetting("AllowedHosts", "rawnaq.example.com");
                host.UseSetting("DataProtection:KeysDirectory", keysDir);
                host.UseSetting("DataProtection:CertificatePath", pfxPath);
                host.UseSetting("DataProtection:CertificatePassword", pfxPassword);
            });

        static void AssertProductionStartupFails(Action<IWebHostBuilder> configure)
        {
            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            {
                host.UseEnvironment("Production");
                configure(host);
            });
            Assert.ThrowsAny<Exception>(() => _ = app.Services);
        }

        static void AssertSecurityHeaders(HttpResponseMessage response, bool expectStrictNoReferrer, bool expectHsts)
        {
            var csp = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("default-src 'self'", csp, StringComparison.Ordinal);
            Assert.Contains("script-src 'self'", csp, StringComparison.Ordinal);
            Assert.Contains("object-src 'none'", csp, StringComparison.Ordinal);
            Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
            Assert.Equal("nosniff", string.Join(",", response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal("DENY", string.Join(",", response.Headers.GetValues("X-Frame-Options")));
            Assert.Equal("same-origin", string.Join(",", response.Headers.GetValues("Cross-Origin-Opener-Policy")));
            Assert.Equal("same-origin", string.Join(",", response.Headers.GetValues("Cross-Origin-Resource-Policy")));
            Assert.Equal(expectStrictNoReferrer ? "no-referrer" : "strict-origin-when-cross-origin",
                string.Join(",", response.Headers.GetValues("Referrer-Policy")));
            Assert.True(response.Headers.Contains("Permissions-Policy"));
            if (expectHsts)
                Assert.True(response.Headers.Contains("Strict-Transport-Security"));
        }
    }

    [Fact]
    public async Task ForwardedHeadersAndOpenRedirectsEnforceTrustBoundaries()
    {
        var cancellation = TestContext.Current.CancellationToken;

        // 1. Untrusted ForwardedHeaders disabled: spoofed X-Forwarded-For is ignored.
        using (var untrusted = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
               {
                   host.UseEnvironment("Testing");
                   host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
               }))
        {
            untrusted.UseKestrel(0);
            using var defaultClient = untrusted.CreateClient();
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = defaultClient.BaseAddress
            };
            var (cookie, token) = await FetchLoginFormAsync(client, cancellation);

            var hitRateLimit = false;
            for (var attempt = 0; attempt < 25; attempt++)
            {
                using var post = CreateFormPost("/Account/Login?culture=en", cookie, token, new Dictionary<string, string>
                {
                    ["Input.Email"] = "",
                    ["Input.Password"] = ""
                });
                post.Headers.TryAddWithoutValidation("X-Forwarded-For", $"198.51.100.{attempt + 1}");
                using var response = await client.SendAsync(post, cancellation);
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    hitRateLimit = true;
                    break;
                }
            }
            Assert.True(hitRateLimit, "Spoofed X-Forwarded-For headers must not bypass rate limiting when proxy is untrusted.");

            // Open redirect attempts must be rejected or stripped to local index/returnUrl=safe.
            foreach (var evilUrl in new[] { "//evil.com", "/\\evil.com", "https://evil.com" })
            {
                using var prefPost = CreateFormPost("/Preferences", cookie, token, new Dictionary<string, string>
                {
                    ["theme"] = "dark",
                    ["returnUrl"] = evilUrl
                });
                using var redirect = await client.SendAsync(prefPost, cancellation);
                Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
                var location = redirect.Headers.Location?.ToString() ?? "";
                Assert.False(location.Contains("evil.com", StringComparison.OrdinalIgnoreCase), $"Unsafe redirect location: {location}");
            }
        }

        // 2. Trusted ForwardedHeaders enabled only for configured KnownProxies (ForwardLimit = 1).
        using (var trusted = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
               {
                   host.UseEnvironment("Testing");
                   host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
                   host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                   {
                       ["ReverseProxy:KnownProxies:0"] = "127.0.0.1",
                       ["ReverseProxy:KnownProxies:1"] = "::1"
                   }));
               }))
        {
            trusted.UseKestrel(0);
            using var defaultClient = trusted.CreateClient();
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = defaultClient.BaseAddress
            };
            var (cookie, token) = await FetchLoginFormAsync(client, cancellation);

            for (var i = 0; i < 20; i++)
            {
                using var post = CreateFormPost("/Account/Login?culture=en", cookie, token, new Dictionary<string, string>
                {
                    ["Input.Email"] = "",
                    ["Input.Password"] = ""
                });
                post.Headers.TryAddWithoutValidation("X-Forwarded-For", "192.0.2.1, 203.0.113.10");
                using var response = await client.SendAsync(post, cancellation);
                Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            }

            // 21st request for rightmost proxy-appended IP 203.0.113.10 hits 429 even if left spoofed chain changes.
            using (var blocked = CreateFormPost("/Account/Login?culture=en", cookie, token, new Dictionary<string, string>
                   {
                       ["Input.Email"] = "",
                       ["Input.Password"] = ""
                   }))
            {
                blocked.Headers.TryAddWithoutValidation("X-Forwarded-For", "192.0.2.99, 203.0.113.10");
                using var response = await client.SendAsync(blocked, cancellation);
                Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
            }

            // Distinct trusted downstream IP 203.0.113.11 retains its own clean quota.
            using (var cleanClient = CreateFormPost("/Account/Login?culture=en", cookie, token, new Dictionary<string, string>
                   {
                       ["Input.Email"] = "",
                       ["Input.Password"] = ""
                   }))
            {
                cleanClient.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.11");
                using var response = await client.SendAsync(cleanClient, cancellation);
                Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            }
        }
    }

    internal static async Task<(string CookieHeader, string Token)> FetchLoginFormAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var get = await client.GetAsync("/Account/Login?culture=en", cancellationToken);
        var html = await get.Content.ReadAsStringAsync(cancellationToken);
        var match = Regex.Match(html, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
        Assert.True(match.Success, "Expected antiforgery hidden input on login form.");
        var cookies = get.Headers.TryGetValues("Set-Cookie", out var values)
            ? string.Join("; ", values.Select(v => v.Split(';', 2)[0]))
            : "";
        return (cookies, WebUtility.HtmlDecode(match.Groups[1].Value));
    }

    internal static HttpRequestMessage CreateFormPost(string uri, string cookieHeader, string token, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = token;
        var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new FormUrlEncodedContent(fields) };
        if (!string.IsNullOrEmpty(cookieHeader))
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        return request;
    }
}

[Collection("IsolatedMySql")]
public sealed class SecurityAuditTests
{
    private const string Password = "disposable security audit passphrase";
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact(Skip = "Dedicated isolated MySQL credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task SecurityHardeningMigrationPreservesAndClassifiesLegacyRecords()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var migration = ReadConnection(MigrationVariable);
        await using var ddl = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(migration.ConnectionString).Options);

        var migrations = ddl.Database.GetMigrations().ToArray();
        var prevMigration = migrations.Single(m => m.EndsWith("_AccountSettingsAndDeletion", StringComparison.Ordinal));
        var hardeningMigration = migrations.Single(m => m.EndsWith("_SecurityAuditHardening", StringComparison.Ordinal));
        var migrator = ddl.GetService<IMigrator>();

        await migrator.MigrateAsync(prevMigration, cancellation);
        var preUserId = await SeedUserDirectAsync(ddl, $"premig-{Guid.NewGuid():N}@example.invalid", cancellation);
        var preAccount = new Account();
        preAccount.Rename("PreMigTenant");
        var preAccount2 = new Account();
        preAccount2.Rename("PreMigTenant2");
        ddl.Accounts.AddRange(preAccount, preAccount2);
        await ddl.SaveChangesAsync(cancellation);

        try
        {
            await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc) VALUES
                    ({preAccount.Id}, {preUserId}, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({preAccount2.Id}, {preUserId}, 2, 0, 0, 0, 1, UTC_TIMESTAMP(6));
                INSERT INTO MerchantTeamAudit (AccountId, ActorId, TargetId, InvitationId, Action, AtUtc) VALUES
                    ({preAccount2.Id}, {preUserId}, {preUserId}, NULL, 'Left', UTC_TIMESTAMP(6));
                INSERT INTO AuditLog (AtUtc, ActorId, TargetId, Action, `Before`, `After`, Reason, CorrelationId) VALUES
                    (UTC_TIMESTAMP(6), {preUserId}, {preUserId}, 'StaffRoleChanged', 'Support', 'Finance', 'PreMigrationUser', 'corr-pre-user'),
                    (UTC_TIMESTAMP(6), {preUserId}, {preAccount.Id}, 'TenantRenamed', 'Old', 'PreMigTenant', 'AccountSettings', 'corr-pre-account');
                """, cancellation);

            await migrator.MigrateAsync(hardeningMigration, cancellation);
            Assert.Contains(hardeningMigration, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
            Assert.Equal(1L, await ddl.Database.SqlQuery<long>($"""
                SELECT Status AS Value FROM MerchantMemberships WHERE AccountId={preAccount.Id} AND UserId={preUserId}
                """).SingleAsync(cancellation));
            Assert.Equal(2L, await ddl.Database.SqlQuery<long>($"""
                SELECT Status AS Value FROM MerchantMemberships WHERE AccountId={preAccount2.Id} AND UserId={preUserId}
                """).SingleAsync(cancellation));
            Assert.Equal("User", await ddl.Database.SqlQuery<string>($"""
                SELECT EntityType AS Value FROM AuditLog WHERE CorrelationId='corr-pre-user'
                """).SingleAsync(cancellation));
            Assert.Equal("Account", await ddl.Database.SqlQuery<string>($"""
                SELECT EntityType AS Value FROM AuditLog WHERE CorrelationId='corr-pre-account'
                """).SingleAsync(cancellation));

            await migrator.MigrateAsync(prevMigration, cancellation);
            Assert.DoesNotContain(hardeningMigration, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
            await ddl.Database.MigrateAsync(cancellation);
            Assert.Contains(hardeningMigration, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
        }
        finally
        {
            await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM AuditLog WHERE CorrelationId IN ('corr-pre-user', 'corr-pre-account');
                DELETE FROM MerchantTeamAudit WHERE AccountId IN ({preAccount.Id}, {preAccount2.Id});
                DELETE FROM MerchantMemberships WHERE AccountId IN ({preAccount.Id}, {preAccount2.Id});
                DELETE FROM AspNetUsers WHERE Id = {preUserId};
                DELETE FROM Accounts WHERE Id IN ({preAccount.Id}, {preAccount2.Id});
                """, cancellation);
        }
    }

    [Fact(Skip = "Dedicated isolated MySQL credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task SecurityHardeningControlsHoldUnderRealMySql()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        await using var ddl = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(migration.ConnectionString).Options);
        await ddl.Database.MigrateAsync(cancellation);

        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(channel is not null || File.Exists(playwright.Chromium.ExecutablePath), "Chromium is required.");
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = channel });
        var clock = new TestClock();
        var logCapture = new System.Collections.Concurrent.ConcurrentQueue<string>();

        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString }));
            host.ConfigureLogging(logging => logging.AddProvider(new CapturingLoggerProvider(logCapture)));
            host.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(clock);
            });
        });
        app.UseKestrel(0);
        using var rootClient = app.CreateClient();

        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
        var owner = await CreateUserAsync(users, UserKind.Merchant);
        var unaffiliated = await CreateUserAsync(users, UserKind.Merchant);
        var bruteUser = await CreateUserAsync(users, UserKind.Merchant);
        var challengeUser = await CreateUserAsync(users, UserKind.Merchant);
        var deletionUser = await CreateUserAsync(users, UserKind.Merchant);
        var rateUser = await CreateUserAsync(users, UserKind.Merchant);
        var twoFactorFailUser = await CreateUserAsync(users, UserKind.Merchant);
        var passwordFailUser = await CreateUserAsync(users, UserKind.Merchant);
        var xssUser = await CreateUserAsync(users, UserKind.Merchant);
        var admin = await CreateUserAsync(users, UserKind.Staff);
        var staffFailAdmin = await CreateUserAsync(users, UserKind.Staff);

        Assert.True((await users.AddToRoleAsync(admin, PlatformAccess.SuperAdmin)).Succeeded);
        Assert.True((await users.AddToRoleAsync(staffFailAdmin, PlatformAccess.SuperAdmin)).Succeeded);
        foreach (var mfaUser in new[] { admin, staffFailAdmin, challengeUser })
        {
            Assert.True((await users.ResetAuthenticatorKeyAsync(mfaUser)).Succeeded);
            Assert.True((await users.SetTwoFactorEnabledAsync(mfaUser, true)).Succeeded);
        }
        var adminSecret = (await users.GetAuthenticatorKeyAsync(admin))!;
        var staffFailSecret = (await users.GetAuthenticatorKeyAsync(staffFailAdmin))!;
        var challengeSecret = (await users.GetAuthenticatorKeyAsync(challengeUser))!;

        var tenantActive = new Account();
        tenantActive.Rename("ActiveAuditTenant");
        var tenantSuspended = new Account();
        tenantSuspended.Rename("SuspendedAuditTenant");
        tenantSuspended.Suspend();
        var tenantSingleOwner = new Account();
        tenantSingleOwner.Rename("DeletionHoldTenant");
        ddl.Accounts.AddRange(tenantActive, tenantSuspended, tenantSingleOwner);
        await ddl.SaveChangesAsync(cancellation);

        var createdExtraAccountIds = new List<long>();
        var createdExtraUserIds = new List<long>();
        var knownAdminCodes = new HashSet<string>();

        try
        {
            await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, Status, IsActive, Purchase, Consume, Version, JoinedAtUtc) VALUES
                    ({tenantActive.Id}, {owner.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({tenantActive.Id}, {unaffiliated.Id}, 3, 1, 1, 1, 1, 1, UTC_TIMESTAMP(6)),
                    ({tenantSuspended.Id}, {owner.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({tenantSingleOwner.Id}, {owner.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({tenantActive.Id}, {bruteUser.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({tenantActive.Id}, {rateUser.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({tenantActive.Id}, {twoFactorFailUser.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({tenantActive.Id}, {passwordFailUser.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({tenantActive.Id}, {xssUser.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({tenantActive.Id}, {challengeUser.Id}, 1, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6));
                """, cancellation);

            var ctxOptions = new BrowserNewContextOptions { BaseURL = rootClient.BaseAddress!.AbsoluteUri };

            // --- 1. SEC-02: Suspended account exclusion, Left/Removed restriction, Re-accept resets Status & grants, Concurrent race ---
            await using (var ctx1 = await browser.NewContextAsync(ctxOptions))
            await using (var ctx2 = await browser.NewContextAsync(ctxOptions))
            {
                var ownerPage = await ctx1.NewPageAsync();
                var userPage = await ctx2.NewPageAsync();
                await LoginAsync(ownerPage, owner.Email!);
                await LoginAsync(userPage, unaffiliated.Email!);

                // Suspended account must NEVER permit merchant team operations or AllowsAsync.
                var suspendedStatus = (await ctx1.APIRequest.GetAsync($"/Account/TenantSettings/{tenantSuspended.Id}?culture=en")).Status;
                Assert.Equal(404, suspendedStatus);

                // Unaffiliated leaves tenantActive cleanly via TenantSettings Leave POST.
                await userPage.GotoAsync($"/Account/TenantSettings/{tenantActive.Id}?culture=en");
                await userPage.Locator("form[action*='handler=Leave'] button[type=submit]").ClickAsync();
                await Assertions.Expect(userPage.Locator("#login-password")).ToBeVisibleAsync();

                Assert.Equal(2L, await ddl.Database.SqlQuery<long>($"""
                    SELECT Status AS Value FROM MerchantMemberships WHERE AccountId={tenantActive.Id} AND UserId={unaffiliated.Id}
                    """).SingleAsync(cancellation));

                // Sign back in -> restricted to personal settings & accepting invitations (NO ActiveMerchantClaim).
                await LoginAsync(userPage, unaffiliated.Email!);
                Assert.Equal(200, (await ctx2.APIRequest.GetAsync("/Account/Settings?culture=en")).Status);
                Assert.Equal(200, (await ctx2.APIRequest.GetAsync("/Account/TwoFactor?culture=en")).Status);
                Assert.Equal(200, (await ctx2.APIRequest.GetAsync("/Account/Password/change?culture=en")).Status);
                Assert.Equal(200, (await ctx2.APIRequest.GetAsync("/Account/Sessions?culture=en")).Status);
                Assert.Equal(200, (await ctx2.APIRequest.GetAsync("/Account/AcceptTeamInvitation?culture=en")).Status);
                foreach (var forbiddenRoute in new[]
                         {
                             "/Account/Scopes?culture=en",
                             $"/Account/Team/{tenantActive.Id}?culture=en",
                             $"/Account/TenantSettings/{tenantActive.Id}?culture=en",
                             "/Admin"
                         })
                {
                    Assert.Equal(403, (await ctx2.APIRequest.GetAsync(forbiddenRoute)).Status);
                }
                var sessionsHtml = await (await ctx2.APIRequest.GetAsync("/Account/Sessions?culture=en")).TextAsync();
                Assert.DoesNotContain("/Account/Scopes", sessionsHtml, StringComparison.Ordinal);

                // Owner re-invites same user; re-accept resets Status=Active (1) & clears old Purchase=1/Consume=1 grants.
                await ownerPage.GotoAsync($"/Account/Team/{tenantActive.Id}?culture=en");
                await ownerPage.Locator("form[action*='handler=Invite'] input[name=address]").FillAsync(unaffiliated.Email!);
                await ownerPage.Locator("form[action*='handler=Invite'] select[name=role]").SelectOptionAsync("Reviewer");
                await ownerPage.Locator("form[action*='handler=Invite'] button[type=submit]").ClickAsync();
                var inviteMail = await ReadMailAsync(unaffiliated.Email!, cancellation);
                var inviteLink = new Uri(inviteMail[^1]);
                await userPage.GotoAsync(inviteLink.AbsoluteUri);
                await Assertions.Expect(userPage.Locator("form[action*='handler=Accept']")).ToBeVisibleAsync();
                await userPage.Locator("form[action*='handler=Accept'] button[type=submit]").ClickAsync();
                await Assertions.Expect(userPage.Locator("a[href*='/Account/Scopes']")).ToHaveCountAsync(0); // signed out / needs re-login for refreshed claim
                await LoginAsync(userPage, unaffiliated.Email!);
                Assert.Equal(200, (await ctx2.APIRequest.GetAsync("/Account/Scopes?culture=en")).Status);

                Assert.Equal(1L, await ddl.Database.SqlQuery<long>($"""
                    SELECT Status AS Value FROM MerchantMemberships WHERE AccountId={tenantActive.Id} AND UserId={unaffiliated.Id}
                    """).SingleAsync(cancellation));
                Assert.Equal(0L, await ddl.Database.SqlQuery<long>($"""
                    SELECT Purchase + Consume AS Value FROM MerchantMemberships WHERE AccountId={tenantActive.Id} AND UserId={unaffiliated.Id}
                    """).SingleAsync(cancellation));

                // Owner removes user -> Status = Removed (3) and blocked again on direct merchant pages after re-auth.
                await ownerPage.GotoAsync($"/Account/Team/{tenantActive.Id}?culture=en");
                await ownerPage.Locator($"form[action*='handler=Member']:has(input[name=memberId][value='{unaffiliated.Id}']) button[name=remove][value='true']").ClickAsync();
                Assert.Equal(3L, await ddl.Database.SqlQuery<long>($"""
                    SELECT Status AS Value FROM MerchantMemberships WHERE AccountId={tenantActive.Id} AND UserId={unaffiliated.Id}
                    """).SingleAsync(cancellation));
                await LoginAsync(userPage, unaffiliated.Email!);
                Assert.Equal(403, (await ctx2.APIRequest.GetAsync("/Account/Scopes?culture=en")).Status);

                // Concurrent Leave + Owner Remove race over real authenticated HTTP POSTs preserves consistent state cleanly.
                var raceMember = await CreateUserAsync(users, UserKind.Merchant);
                createdExtraUserIds.Add(raceMember.Id);
                await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO MerchantMemberships (AccountId, UserId, Role, Status, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                    VALUES ({tenantActive.Id}, {raceMember.Id}, 3, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6));
                    """, cancellation);
                await using (var raceCtx = await browser.NewContextAsync(ctxOptions))
                {
                    var racePage = await raceCtx.NewPageAsync();
                    await LoginAsync(racePage, raceMember.Email!);
                    await racePage.GotoAsync($"/Account/TenantSettings/{tenantActive.Id}?culture=en");
                    var leaveCsrf = await racePage.Locator("form[action*='handler=Leave'] input[name=__RequestVerificationToken]").InputValueAsync();
                    await ownerPage.GotoAsync($"/Account/Team/{tenantActive.Id}?culture=en");
                    var memberCsrf = await ownerPage.Locator($"form[action*='handler=Member']:has(input[name=memberId][value='{raceMember.Id}']) input[name=__RequestVerificationToken]").InputValueAsync();

                    await Task.WhenAll(
                        raceCtx.APIRequest.PostAsync($"/Account/TenantSettings/{tenantActive.Id}?handler=Leave&culture=en", new()
                        {
                            Form = raceCtx.APIRequest.CreateFormData().Set("__RequestVerificationToken", leaveCsrf)
                        }),
                        ctx1.APIRequest.PostAsync($"/Account/Team/{tenantActive.Id}?handler=Member&culture=en", new()
                        {
                            Form = ctx1.APIRequest.CreateFormData()
                                .Set("__RequestVerificationToken", memberCsrf)
                                .Set("memberId", raceMember.Id.ToString(CultureInfo.InvariantCulture))
                                .Set("role", "Editor")
                                .Set("remove", "true")
                        }));
                }
                var finalStatus = await ddl.Database.SqlQuery<long>($"""
                    SELECT Status AS Value FROM MerchantMemberships WHERE AccountId={tenantActive.Id} AND UserId={raceMember.Id}
                    """).SingleAsync(cancellation);
                var finalActive = await ddl.Database.SqlQuery<long>($"""
                    SELECT IsActive AS Value FROM MerchantMemberships WHERE AccountId={tenantActive.Id} AND UserId={raceMember.Id}
                    """).SingleAsync(cancellation);
                Assert.Equal(0L, finalActive);
                Assert.Contains(finalStatus, new[] { 2L, 3L });
            }

            // --- 2. SEC-01 & SEC-03: SensitiveVerificationGate (5 failures revoke ONLY failing session; 8 failures throttle across sessions) ---
            await using (var attackerCtx = await browser.NewContextAsync(ctxOptions))
            await using (var victimCtx = await browser.NewContextAsync(ctxOptions))
            {
                var attackerPage = await attackerCtx.NewPageAsync();
                var victimPage = await victimCtx.NewPageAsync();
                await LoginAsync(attackerPage, bruteUser.Email!);
                await LoginAsync(victimPage, bruteUser.Email!);

                await attackerPage.GotoAsync("/Account/Settings?culture=en");
                for (var attempt = 1; attempt <= 4; attempt++)
                {
                    await attackerPage.Locator("form[action*='handler=Email'] input[name=email]").FillAsync($"new{attempt}@example.invalid");
                    await attackerPage.Locator("form[action*='handler=Email'] input[name=password]").FillAsync("wrong-password-attempt");
                    await attackerPage.RunAndWaitForResponseAsync(
                        () => attackerPage.Locator("form[action*='handler=Email'] button[type=submit]").ClickAsync(),
                        r => r.Request.Method == "POST");
                    await Assertions.Expect(attackerPage.GetByText("We couldn’t complete the email change.", new() { Exact = false })).ToBeVisibleAsync();
                }

                // 5th wrong attempt revokes attacker session immediately.
                await attackerPage.Locator("form[action*='handler=Email'] input[name=email]").FillAsync("new5@example.invalid");
                await attackerPage.Locator("form[action*='handler=Email'] input[name=password]").FillAsync("wrong-password-attempt");
                await attackerPage.Locator("form[action*='handler=Email'] button[type=submit]").ClickAsync();
                await Assertions.Expect(attackerPage.Locator("#login-password")).ToBeVisibleAsync();

                Assert.Equal(1L, await ddl.Database.SqlQuery<long>($"""
                    SELECT COUNT(*) AS Value FROM AccountSessions
                    WHERE UserId={bruteUser.Id} AND RevokedAtUtc IS NOT NULL AND FailedVerifications >= 5
                    """).SingleAsync(cancellation));

                // Victim's independent session is NOT revoked or locked out!
                var victimGet = await victimCtx.APIRequest.GetAsync("/Account/Settings?culture=en");
                Assert.Equal(200, victimGet.Status);

                // Continue failures from victim session until per-user 8-failure window throttle triggers.
                await victimPage.GotoAsync("/Account/Settings?culture=en");
                for (var attempt = 6; attempt <= 8; attempt++)
                {
                    await victimPage.Locator("form[action*='handler=Email'] input[name=email]").FillAsync($"new{attempt}@example.invalid");
                    await victimPage.Locator("form[action*='handler=Email'] input[name=password]").FillAsync("wrong-password-attempt");
                    await victimPage.RunAndWaitForResponseAsync(
                        () => victimPage.Locator("form[action*='handler=Email'] button[type=submit]").ClickAsync(),
                        r => r.Request.Method == "POST");
                }

                // Even with the CORRECT password on a brand new session, per-user throttle rejects within 5-minute window!
                await using var freshCtx = await browser.NewContextAsync(ctxOptions);
                var freshPage = await freshCtx.NewPageAsync();
                await LoginAsync(freshPage, bruteUser.Email!);
                await freshPage.GotoAsync("/Account/Settings?culture=en");
                await freshPage.Locator("form[action*='handler=Email'] input[name=email]").FillAsync($"valid-{Guid.NewGuid():N}@example.invalid");
                await freshPage.Locator("form[action*='handler=Email'] input[name=password]").FillAsync(Password);
                await freshPage.Locator("form[action*='handler=Email'] button[type=submit]").ClickAsync();
                await Assertions.Expect(freshPage.Locator("#login-password")).ToBeVisibleAsync();

                // Advance clock > 5m -> throttle resets cleanly.
                clock.Advance(TimeSpan.FromMinutes(6));
            }

            // --- 3. SEC-01b: 5 wrong password attempts on TwoFactor, Password Change, and Admin Staff revoke session ---
            await using (var mfaCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await mfaCtx.NewPageAsync();
                await LoginAsync(p, twoFactorFailUser.Email!);
                for (var i = 0; i < 5; i++)
                {
                    await p.GotoAsync("/Account/TwoFactor?culture=en");
                    await p.Locator("form[action*='handler=Start'] input[name=password]").FillAsync("bad-twofactor-pass");
                    await p.RunAndWaitForResponseAsync(
                        () => p.Locator("form[action*='handler=Start'] button[type=submit]").ClickAsync(),
                        r => r.Request.Method == "POST");
                }
                await Assertions.Expect(p.Locator("#login-password")).ToBeVisibleAsync();
                var postRevoke = await mfaCtx.APIRequest.GetAsync("/Account/TwoFactor?culture=en", new() { MaxRedirects = 0 });
                Assert.Equal(302, postRevoke.Status);
                Assert.Contains("/Account/Login", postRevoke.Headers["location"], StringComparison.OrdinalIgnoreCase);
            }

            await using (var pwdCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await pwdCtx.NewPageAsync();
                await LoginAsync(p, passwordFailUser.Email!);
                for (var i = 0; i < 5; i++)
                {
                    await p.GotoAsync("/Account/Password/change?culture=en");
                    await p.Locator("input[name=Current]").FillAsync("bad-current-pass");
                    await p.Locator("input[name=NewPassword]").FillAsync("next-valid-passphrase-2026");
                    await p.Locator("input[name=Confirmation]").FillAsync("next-valid-passphrase-2026");
                    await p.RunAndWaitForResponseAsync(
                        () => p.Locator("form[action*='change'] button[type=submit]").ClickAsync(),
                        r => r.Request.Method == "POST");
                }
                await Assertions.Expect(p.Locator("#login-password")).ToBeVisibleAsync();
                var postRevoke = await pwdCtx.APIRequest.GetAsync("/Account/Password/change?culture=en", new() { MaxRedirects = 0 });
                Assert.Equal(302, postRevoke.Status);
                Assert.Contains("/Account/Login", postRevoke.Headers["location"], StringComparison.OrdinalIgnoreCase);
            }

            await using (var staffFailCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await staffFailCtx.NewPageAsync();
                await LoginAsync(p, staffFailAdmin.Email!, staff: true);
                await p.Locator("#Code").FillAsync(ComputeTotp(staffFailSecret));
                await p.Locator("form:has(#Code) button[type=submit]").ClickAsync();
                await p.WaitForURLAsync(url => !url.Contains("/Admin/Challenge", StringComparison.OrdinalIgnoreCase));
                for (var i = 0; i < 5; i++)
                {
                    await p.GotoAsync("/Admin/Staff?culture=en");
                    await p.Locator("form[action*='handler=Verify'] input[name=password]").FillAsync("bad-staff-reauth-pass");
                    await p.Locator("form[action*='handler=Verify'] input[name=code]").FillAsync(ComputeTotp(staffFailSecret, -10));
                    await p.RunAndWaitForResponseAsync(
                        () => p.Locator("form[action*='handler=Verify'] button[type=submit]").ClickAsync(),
                        r => r.Request.Method == "POST");
                }
                var postRevoke = await staffFailCtx.APIRequest.GetAsync("/Admin/Staff?culture=en", new() { MaxRedirects = 0 });
                Assert.Equal(302, postRevoke.Status);
                Assert.Contains("/Admin/Login", postRevoke.Headers["location"], StringComparison.OrdinalIgnoreCase);
            }

            // --- 4. SEC-01c: Challenge revocation after 3 bad TOTP codes ---
            await using (var chCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await chCtx.NewPageAsync();
                await LoginAsync(p, challengeUser.Email!);
                await Assertions.Expect(p.Locator("#Code")).ToBeVisibleAsync();
                var wrongCode = ComputeTotp(challengeSecret, -25);
                for (var i = 0; i < 3; i++)
                {
                    await p.Locator("#Code").FillAsync(wrongCode);
                    await p.RunAndWaitForResponseAsync(
                        () => p.Locator("form:has(#Code) button[type=submit]").ClickAsync(),
                        r => r.Request.Method == "POST");
                }
                // After 3 bad attempts, challenge is revoked -> redirect to /Account/Login even if correct code is tried next.
                await Assertions.Expect(p.Locator("#login-password")).ToBeVisibleAsync();
            }

            // --- 5. SEC-03: Authenticated per-user HTTP GlobalLimiter (15 POSTs / min) ---
            await using (var rateCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await rateCtx.NewPageAsync();
                await LoginAsync(p, rateUser.Email!);
                await p.GotoAsync("/Account/Settings?culture=en");
                var csrf = await p.Locator("input[name=__RequestVerificationToken]").First.InputValueAsync();
                var statuses = new List<int>();
                for (var i = 0; i < 16; i++)
                {
                    var res = await rateCtx.APIRequest.PostAsync("/Account/Settings?handler=Profile&culture=en", new()
                    {
                        Form = rateCtx.APIRequest.CreateFormData()
                            .Set("__RequestVerificationToken", csrf)
                            .Set("name", "Rate Check")
                            .Set("locale", "en")
                            .Set("theme", "light")
                    });
                    statuses.Add(res.Status);
                }
                Assert.Contains(429, statuses);
            }

            clock.Advance(TimeSpan.FromMinutes(1));
            // --- 6. SEC-05: Tenant deletion hold & Elapsed personal deletion hold (AwaitingPolicy) ---
            var existingProof = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var existingDigest = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(existingProof)));
            await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, Status, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                VALUES ({tenantSingleOwner.Id}, {deletionUser.Id}, 5, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6));
                INSERT INTO MerchantInvitations (AccountId, IssuerId, Address, NormalizedAddress, Role, Digest, SentAtUtc, ExpiresAtUtc)
                VALUES ({tenantSingleOwner.Id}, {owner.Id}, {xssUser.Email!}, {xssUser.NormalizedEmail!}, 5, {existingDigest},
                    {clock.GetUtcNow().UtcDateTime}, {clock.GetUtcNow().AddHours(48).UtcDateTime});
                """, cancellation);
            await using (var delCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await delCtx.NewPageAsync();
                await LoginAsync(p, owner.Email!);
                await p.GotoAsync($"/Account/TenantSettings/{tenantSingleOwner.Id}?culture=en");
                await p.Locator("form[action*='handler=Deletion'] input[name=password]").FillAsync(Password);
                await p.Locator("form[action*='handler=Deletion'] button[type=submit]").ClickAsync();
                await Assertions.Expect(p.GetByText("Deletion requested.", new() { Exact = false })).ToBeVisibleAsync();

                // While tenant deletion is open: Invite, Rename, AllowsAsync(Consume) all blocked.
                var renameCsrf = await p.Locator("form[action*='handler=Rename'] input[name=__RequestVerificationToken]").InputValueAsync();
                await delCtx.APIRequest.PostAsync($"/Account/TenantSettings/{tenantSingleOwner.Id}?handler=Rename&culture=en", new()
                {
                    Form = delCtx.APIRequest.CreateFormData()
                        .Set("__RequestVerificationToken", renameCsrf)
                        .Set("name", "BlockedRename")
                });
                Assert.Equal("DeletionHoldTenant", await ddl.Database.SqlQuery<string>($"""
                    SELECT DisplayName AS Value FROM Accounts WHERE Id={tenantSingleOwner.Id}
                    """).SingleAsync(cancellation));

                await p.GotoAsync($"/Account/Team/{tenantSingleOwner.Id}?culture=en");
                var inviteCsrf = await p.Locator("form[action*='handler=Invite'] input[name=__RequestVerificationToken]").InputValueAsync();
                await delCtx.APIRequest.PostAsync($"/Account/Team/{tenantSingleOwner.Id}?handler=Invite&culture=en", new()
                {
                    Form = delCtx.APIRequest.CreateFormData()
                        .Set("__RequestVerificationToken", inviteCsrf)
                        .Set("address", $"blk-{Guid.NewGuid():N}@example.invalid")
                        .Set("role", "Editor")
                });
                Assert.Equal(1L, await ddl.Database.SqlQuery<long>($"""
                    SELECT COUNT(*) AS Value FROM MerchantInvitations WHERE AccountId={tenantSingleOwner.Id}
                    """).SingleAsync(cancellation));
                var memberForm = p.Locator($"form[action*='handler=Member']:has(input[name=memberId][value='{deletionUser.Id}'])");
                var memberCsrf = await memberForm.Locator("input[name=__RequestVerificationToken]").InputValueAsync();
                var roleResponse = await delCtx.APIRequest.PostAsync($"/Account/Team/{tenantSingleOwner.Id}?handler=Member&culture=en", new()
                {
                    Form = delCtx.APIRequest.CreateFormData().Set("__RequestVerificationToken", memberCsrf)
                        .Set("memberId", deletionUser.Id.ToString(CultureInfo.InvariantCulture)).Set("role", "Editor")
                });
                Assert.Equal(403, roleResponse.Status);
                await using (var inviteContext = await browser.NewContextAsync(ctxOptions))
                {
                    var invitePage = await inviteContext.NewPageAsync();
                    await LoginAsync(invitePage, xssUser.Email!);
                    await invitePage.GotoAsync($"/Account/AcceptTeamInvitation?culture=en#{existingProof}");
                    await invitePage.GetByRole(AriaRole.Button, new() { Name = "Accept invitation" }).ClickAsync();
                    Assert.Equal(0L, await ddl.Database.SqlQuery<long>($"""
                        SELECT COUNT(*) AS Value FROM MerchantMemberships
                        WHERE UserId={xssUser.Id} AND AccountId={tenantSingleOwner.Id}
                        """).SingleAsync(cancellation));
                    Assert.Equal(1L, await ddl.Database.SqlQuery<long>($"""
                        SELECT COUNT(*) AS Value FROM MerchantInvitations WHERE Digest={existingDigest} AND ClosedAtUtc IS NULL
                        """).SingleAsync(cancellation));
                }

                await using (var checkScope = app.Services.CreateAsyncScope())
                {
                    SetPrincipal(checkScope.ServiceProvider, owner.Id, owner.SecurityStamp!, isMerchant: true, activeMerchant: true);
                    var teamSvc = checkScope.ServiceProvider.GetRequiredService<IMerchantTeam>();
                    Assert.False(await teamSvc.AllowsAsync(tenantSingleOwner.Id, MerchantPermission.Consume, cancellation));
                }

                // Cancel tenant deletion so owner state stays normal afterward.
                await p.GotoAsync($"/Account/TenantSettings/{tenantSingleOwner.Id}?culture=en");
                await p.Locator("form[action*='handler=Deletion'] input[name=password]").FillAsync(Password);
                await p.Locator("form[action*='handler=Deletion'] button[type=submit]").ClickAsync();
            }

            await using (var holdCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await holdCtx.NewPageAsync();
                await LoginAsync(p, deletionUser.Email!);
                await p.GotoAsync("/Account/Settings?culture=en");
                await p.Locator("form[action*='handler=Deletion'] input[name=password]").FillAsync(Password);
                await p.Locator("form[action*='handler=Deletion'] button[type=submit]").ClickAsync();
                await Assertions.Expect(p.GetByText("Deletion requested.", new() { Exact = false })).ToBeVisibleAsync();

                clock.Advance(TimeSpan.FromDays(14));
                await LoginAsync(p, deletionUser.Email!);
                await p.GotoAsync("/Account/Settings?culture=en");

                Assert.Equal(200, (await holdCtx.APIRequest.GetAsync("/Account/Settings?culture=en")).Status);
                Assert.Equal(200, (await holdCtx.APIRequest.GetAsync("/Account/Sessions?culture=en")).Status);
                Assert.Equal(403, (await holdCtx.APIRequest.GetAsync("/Account/TwoFactor?culture=en")).Status);
                Assert.Equal(403, (await holdCtx.APIRequest.GetAsync("/Account/Password/change?culture=en")).Status);
                Assert.Equal(403, (await holdCtx.APIRequest.GetAsync("/Account/AcceptTeamInvitation?culture=en")).Status);

                var settingsCsrf = await p.Locator("form[action*='/Account/Logout'] input[name=__RequestVerificationToken]").First.InputValueAsync();
                var blockedPost = await holdCtx.APIRequest.PostAsync("/Account/Settings?handler=Profile&culture=en", new()
                {
                    Form = holdCtx.APIRequest.CreateFormData()
                        .Set("__RequestVerificationToken", settingsCsrf)
                        .Set("name", "Blocked Edit")
                        .Set("locale", "en")
                        .Set("theme", "light")
                });
                Assert.Equal(403, blockedPost.Status);
                Assert.Equal(1L, await ddl.Database.SqlQuery<long>($"""
                    SELECT COUNT(*) AS Value FROM AspNetUsers WHERE Id={deletionUser.Id}
                    """).SingleAsync(cancellation));
            }

            // --- 7. SEC-06, SEC-07, SEC-08, SEC-09: XSS, CRLF rejection, Audit separation & secret absence, Concurrent ConfirmAsync ---
            await using (var secCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await secCtx.NewPageAsync();
                await LoginAsync(p, xssUser.Email!);
                await p.GotoAsync("/Account/Settings?culture=en");

                // Literal display-name punctuation must be encoded by the renderer.
                await p.Locator("form[action*='handler=Profile'] input[name=name]").FillAsync("<Rawnaq & Team>");
                await p.Locator("form[action*='handler=Profile'] button[type=submit]").ClickAsync();
                var settingsBody = await (await secCtx.APIRequest.GetAsync("/Account/Settings?culture=en")).TextAsync();
                Assert.Contains("&lt;Rawnaq &amp; Team&gt;", settingsBody, StringComparison.Ordinal);

                // Missing Antiforgery CSRF token rejected with 400.
                var missingCsrf = await secCtx.APIRequest.PostAsync("/Account/Settings?handler=Profile&culture=en", new()
                {
                    Form = secCtx.APIRequest.CreateFormData().Set("name", "NoCsrf").Set("locale", "en").Set("theme", "light")
                });
                Assert.Equal(400, missingCsrf.Status);

                // Control characters rejected by real HTTP POST handlers.
                var profileCsrf = await p.Locator("form[action*='handler=Profile'] input[name=__RequestVerificationToken]").InputValueAsync();
                await secCtx.APIRequest.PostAsync("/Account/Settings?handler=Profile&culture=en", new()
                {
                    Form = secCtx.APIRequest.CreateFormData()
                        .Set("__RequestVerificationToken", profileCsrf)
                        .Set("name", "Line1\r\nLine2")
                        .Set("locale", "en")
                        .Set("theme", "light")
                });
                Assert.DoesNotContain("\r", await ddl.Database.SqlQuery<string>($"""
                    SELECT DisplayName AS Value FROM AspNetUsers WHERE Id={xssUser.Id}
                    """).SingleAsync(cancellation), StringComparison.Ordinal);

                await p.GotoAsync($"/Account/TenantSettings/{tenantActive.Id}?culture=en");
                var tenantRenameCsrf = await p.Locator("form[action*='handler=Rename'] input[name=__RequestVerificationToken]").InputValueAsync();
                await secCtx.APIRequest.PostAsync($"/Account/TenantSettings/{tenantActive.Id}?handler=Rename&culture=en", new()
                {
                    Form = secCtx.APIRequest.CreateFormData()
                        .Set("__RequestVerificationToken", tenantRenameCsrf)
                        .Set("name", "Bad\0Name")
                });
                Assert.Equal("ActiveAuditTenant", await ddl.Database.SqlQuery<string>($"""
                    SELECT DisplayName AS Value FROM Accounts WHERE Id={tenantActive.Id}
                    """).SingleAsync(cancellation));
            }

            // Staff login, audit EntityType separation + correlation + zero passwords/tokens in AuditLog.
            await using (var adminCtx = await browser.NewContextAsync(ctxOptions))
            {
                var p = await adminCtx.NewPageAsync();
                await LoginAsync(p, admin.Email!, staff: true);
                await p.Locator("#Code").FillAsync(NextTotp(adminSecret, knownAdminCodes));
                await p.Locator("form:has(#Code) button[type=submit]").ClickAsync();
                await p.WaitForURLAsync(url => !url.Contains("/Admin/Challenge", StringComparison.OrdinalIgnoreCase));
                var auditHtml = await (await adminCtx.APIRequest.GetAsync("/Admin/Audit?culture=en")).TextAsync();
                Assert.Contains("User account", auditHtml, StringComparison.Ordinal);
                Assert.Contains("Merchant account", auditHtml, StringComparison.Ordinal);
            }

            Assert.Equal(0L, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM AuditLog
                WHERE COALESCE(CorrelationId, '') = '' OR COALESCE(EntityType, '') NOT IN ('User', 'Account')
                """).SingleAsync(cancellation));
            Assert.Equal(0L, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM AuditLog
                WHERE LOCATE({Password}, COALESCE(`Before`, '')) > 0 OR LOCATE({Password}, COALESCE(`After`, '')) > 0
                   OR LOCATE({adminSecret}, COALESCE(`Before`, '')) > 0 OR LOCATE({adminSecret}, COALESCE(`After`, '')) > 0
                """).SingleAsync(cancellation));

            foreach (var logLine in logCapture)
            {
                Assert.DoesNotContain(Password, logLine, StringComparison.Ordinal);
                Assert.DoesNotContain(adminSecret, logLine, StringComparison.Ordinal);
                Assert.DoesNotContain(staffFailSecret, logLine, StringComparison.Ordinal);
                Assert.DoesNotContain(challengeSecret, logLine, StringComparison.Ordinal);
            }

            // Concurrent Registration.ConfirmAsync race: at most 1 confirmation succeeds!
            await using (var regScope = app.Services.CreateAsyncScope())
            {
                var regSvc = regScope.ServiceProvider.GetRequiredService<IRegistration>();
                var regEmail = $"race-{Guid.NewGuid():N}@example.invalid";
                await regSvc.RegisterAsync(new MerchantRegistration("Race User", regEmail, Password, "en", "v1", "v1"),
                    new Uri("https://localhost/Account/Confirm"), cancellation);
                var regMail = await ReadMailAsync(regEmail, cancellation);
                var confirmUri = new Uri(regMail[^1]);
                var parts = confirmUri.Fragment[1..].Split('.', 2);
                var regUserId = long.Parse(parts[0], CultureInfo.InvariantCulture);
                var regToken = parts[1];
                createdExtraUserIds.Add(regUserId);
                var accId = await ddl.Database.SqlQuery<long>($"""
                    SELECT AccountId AS Value FROM MerchantMemberships WHERE UserId={regUserId}
                    """).SingleAsync(cancellation);
                createdExtraAccountIds.Add(accId);

                var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
                {
                    await using var s = app.Services.CreateAsyncScope();
                    return await s.ServiceProvider.GetRequiredService<IRegistration>().ConfirmAsync(regUserId, regToken, cancellation);
                }));
                Assert.Equal(1, results.Count(x => x));
            }
        }
        finally
        {
            var userIds = new[]
                {
                    owner.Id, unaffiliated.Id, bruteUser.Id, challengeUser.Id, deletionUser.Id,
                    rateUser.Id, twoFactorFailUser.Id, passwordFailUser.Id, xssUser.Id, admin.Id, staffFailAdmin.Id
                }
                .Concat(createdExtraUserIds).ToArray();
            var accountIds = new[] { tenantActive.Id, tenantSuspended.Id, tenantSingleOwner.Id }
                .Concat(createdExtraAccountIds).ToArray();
            foreach (var aid in accountIds)
            {
                await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                    DELETE d FROM MerchantInvitationDeliveries d
                    INNER JOIN MerchantInvitations i ON i.Id = d.InvitationId
                    WHERE i.AccountId = {aid};
                    DELETE FROM MerchantTeamAudit WHERE AccountId = {aid};
                    DELETE FROM MerchantInvitations WHERE AccountId = {aid};
                    DELETE FROM AuditLog WHERE TargetId = {aid};
                    DELETE FROM MerchantMemberships WHERE AccountId = {aid};
                    """, cancellation);
            }
            foreach (var uid in userIds)
            {
                await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                    DELETE FROM UserNotificationPreferences WHERE UserId = {uid};
                    DELETE FROM RegistrationConsents WHERE UserId = {uid};
                    DELETE FROM VerificationOutbox WHERE UserId = {uid};
                    DELETE FROM AccountDeletionRequests WHERE RequestedBy = {uid};
                    DELETE FROM EmailChangeRequests WHERE UserId = {uid};
                    DELETE FROM AccountSessions WHERE UserId = {uid};
                    DELETE FROM TwoFactorProofs WHERE UserId = {uid};
                    DELETE FROM TwoFactorRecoveryCodes WHERE UserId = {uid};
                    DELETE FROM TwoFactorAudit WHERE UserId = {uid};
                    DELETE FROM AuditLog WHERE ActorId = {uid} OR TargetId = {uid};
                    DELETE FROM MerchantMemberships WHERE UserId = {uid};
                    DELETE FROM AspNetUserRoles WHERE UserId = {uid};
                    DELETE FROM AspNetUsers WHERE Id = {uid};
                    """, cancellation);
            }
            foreach (var aid in accountIds)
            {
                await ddl.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM Accounts WHERE Id = {aid};", cancellation);
            }
        }
    }

    private static async Task<RawnaqUser> CreateUserAsync(UserManager<RawnaqUser> users, UserKind kind)
    {
        var email = $"sec-{Guid.NewGuid():N}@example.invalid";
        var user = new RawnaqUser { Email = email, UserName = email, EmailConfirmed = true, DisplayName = "Security Audit", Kind = kind };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        return user;
    }

    private static async Task<long> SeedUserDirectAsync(RawnaqDbContext ddl, string email, CancellationToken cancellationToken)
    {
        var norm = email.ToUpperInvariant();
        await ddl.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO AspNetUsers (UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount,
                DisplayName, Locale, Theme, Kind, IsActive)
            VALUES ({email}, {norm}, {email}, {norm}, 1,
                {Guid.NewGuid().ToString("N")}, {Guid.NewGuid().ToString("N")}, 0, 0, 1, 0,
                'PreMig', 'en', 'system', 1, 1);
            """, cancellationToken);
        return await ddl.Database.SqlQuery<long>($"SELECT Id AS Value FROM AspNetUsers WHERE NormalizedEmail={norm}").SingleAsync(cancellationToken);
    }

    private static void SetPrincipal(IServiceProvider provider, long userId, string stamp, bool isMerchant, bool activeMerchant)
    {
        var accessor = provider.GetRequiredService<IHttpContextAccessor>();
        var claims = new List<System.Security.Claims.Claim>
        {
            new(System.Security.Claims.ClaimTypes.NameIdentifier, userId.ToString(CultureInfo.InvariantCulture)),
            new(IdentityAccess.LocaleClaim, "en"),
            new("AspNet.Identity.SecurityStamp", stamp)
        };
        if (isMerchant)
            claims.Add(new(IdentityAccess.MerchantClaim, "true"));
        if (activeMerchant)
            claims.Add(new(IdentityAccess.ActiveMerchantClaim, "true"));
        accessor.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(claims, IdentityConstants.ApplicationScheme))
        };
    }

    private static async Task LoginAsync(IPage page, string email, bool staff = false)
    {
        await page.GotoAsync(staff ? "/Admin/Login?culture=en" : "/Account/Login?culture=en");
        await page.Locator("#Input_Email").FillAsync(email);
        await page.Locator("#login-password").FillAsync(Password);
        await page.Locator("form:has(#login-password) button[type=submit]").ClickAsync();
        await page.WaitForURLAsync(url =>
            !url.Contains("/Account/Login", StringComparison.OrdinalIgnoreCase) &&
            !url.Contains("/Admin/Login", StringComparison.OrdinalIgnoreCase));
    }

    private static string ComputeTotp(string base32Secret, int stepOffset = 0)
    {
        var bytes = DecodeBase32(base32Secret);
        var counter = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30) + stepOffset;
        var msg = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(msg);
        using var hmac = new HMACSHA1(bytes);
        var hash = hmac.ComputeHash(msg);
        var offset = hash[^1] & 0x0F;
        var code = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (code % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static string NextTotp(string secret, HashSet<string> used)
    {
        for (var offset = -1; offset <= 3; offset++)
        {
            var candidate = ComputeTotp(secret, offset);
            if (used.Add(candidate))
                return candidate;
        }
        return ComputeTotp(secret, 4);
    }

    private static byte[] DecodeBase32(string input)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var cleaned = input.Trim().Replace("=", "", StringComparison.Ordinal).ToUpperInvariant();
        var result = new List<byte>();
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var c in cleaned)
        {
            var val = alphabet.IndexOf(c);
            if (val < 0)
                continue;
            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                result.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }
        return [.. result];
    }

    private static async Task<string[]> ReadMailAsync(string recipient, CancellationToken cancellationToken)
    {
        var mailbox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rawnaq", "VerificationMail");
        for (var attempt = 0; attempt < 100; attempt++)
        {
            foreach (var path in Directory.Exists(mailbox) ? Directory.EnumerateFiles(mailbox, "*.txt") : [])
            {
                var lines = await File.ReadAllLinesAsync(path, cancellationToken);
                if (lines.Length >= 3 && lines[0] == recipient)
                {
                    File.Delete(path);
                    return lines;
                }
            }
            await Task.Delay(100, cancellationToken);
        }
        throw new TimeoutException($"Local mailbox did not receive mail for {recipient}.");
    }

    private sealed class CapturingLoggerProvider(System.Collections.Concurrent.ConcurrentQueue<string> lines) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(lines);
        public void Dispose() { }

        private sealed class CapturingLogger(System.Collections.Concurrent.ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var line = formatter(state, exception);
                if (!string.IsNullOrEmpty(line))
                    lines.Enqueue(line);
            }
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan delta) => now += delta;
    }
}
