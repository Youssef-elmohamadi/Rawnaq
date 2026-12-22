using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using static Microsoft.Playwright.Assertions;
using static Rawnaq.IntegrationTests.RegistrationDatabaseTests;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class PlatformAccessBrowserTests
{
    private const string Password = "disposable platform test passphrase";
    private readonly Dictionary<string, HashSet<string>> usedCodes = [];
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact(Skip = "Dedicated runtime and migration credentials for rawnaq_identity_test are required.",
        SkipUnless = nameof(HasIsolatedConnections))]
    public async Task StaffPermissionsAndAuditRemainConsistentAcrossLiveRequests()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        Assert.NotEqual(runtime.UserID, migration.UserID);
        await using var ddl = new RawnaqDbContext(TestDatabase.Options(migration.ConnectionString));
        var latest = ddl.Database.GetMigrations().Single(name => name.EndsWith("_RolesPermissionsAndAudit", StringComparison.Ordinal));
        var prior = ddl.Database.GetMigrations().Single(name => name.EndsWith("_PasswordRecovery", StringComparison.Ordinal));
        var migrator = ddl.GetService<IMigrator>();
        await migrator.MigrateAsync(latest, cancellation);
        await migrator.MigrateAsync(prior, cancellation);
        Assert.DoesNotContain(latest, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
        Assert.Equal(0, await ddl.Database.SqlQueryRaw<long>(
            "SELECT COUNT(*) AS Value FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = 'AuditLog'")
            .SingleAsync(cancellation));
        await migrator.MigrateAsync(latest, cancellation);
        Assert.Contains(latest, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
        Assert.Equal(PlatformAccess.Permissions.Count, await ddl.Database.SqlQueryRaw<long>(
            "SELECT COUNT(*) AS Value FROM PlatformPermissions").SingleAsync(cancellation));
        var assigned = await ddl.Database.SqlQueryRaw<string>("""
            SELECT CONCAT(r.Name, '|', p.Code) AS Value
            FROM AspNetRoles r INNER JOIN PlatformRolePermissions p ON p.RoleId = r.Id
            """).ToListAsync(cancellation);
        var expected = from role in PlatformAccess.Roles
                       from permission in PlatformAccess.Permissions
                       where role == PlatformAccess.SuperAdmin || permission.DefaultRoles.Contains(role)
                       select $"{role}|{permission.Code}";
        Assert.Equal(expected.Order(StringComparer.Ordinal), assigned.Order(StringComparer.Ordinal));
        await migrator.MigrateAsync(cancellationToken: cancellation);

        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed.");
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = string.IsNullOrWhiteSpace(channel) ? "chromium" : channel
        });
        var auditFailure = new AuditFailure();
        var clock = new TestClock();
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString }));
            host.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.ConfigureDbContext<RawnaqDbContext>(options => options.AddInterceptors(auditFailure));
            });
        });
        app.UseKestrel(0);
        using var client = app.CreateClient();
        var origin = client.BaseAddress!.AbsoluteUri;
        var fixtures = new List<(long Id, string Email, string Key)>();

        try
        {
            var first = await ProvisionFirstStaffAsync();
            var second = await CreateStaffAsync("Second supervisor");
            var finance = await CreateStaffAsync("Finance fixture", PlatformAccess.Finance);
            var noRole = await CreateStaffAsync("Unassigned employee");

            await using (var scope = app.Services.CreateAsyncScope())
            {
                var bootstrap = scope.ServiceProvider.GetRequiredService<IPlatformBootstrap>();
                Assert.Equal(PlatformAccessResult.AlreadyInitialized, await bootstrap.PromoteAsync(second.Email, Password,
                    SessionBrowserTests.AuthenticatorCode(second.Key), cancellation));
            }

            await using var firstSession = await browser.NewContextAsync(new() { BaseURL = origin });
            await using var secondSession = await browser.NewContextAsync(new() { BaseURL = origin });
            await using var financeSession = await browser.NewContextAsync(new() { BaseURL = origin });
            await using var noRoleSession = await browser.NewContextAsync(new() { BaseURL = origin });
            var firstPage = await firstSession.NewPageAsync();
            var secondPage = await secondSession.NewPageAsync();
            var financePage = await financeSession.NewPageAsync();
            var noRolePage = await noRoleSession.NewPageAsync();

            await EnterCredentialsAsync(firstPage, first.Email);
            await firstPage.GotoAsync("/Admin/Staff");
            await Expect(firstPage.Locator("#login-password")).ToBeVisibleAsync();
            await SignInAsync(firstPage, first.Email, first.Key);
            Assert.Equal(200, (await firstPage.GotoAsync("/Admin?culture=ar"))!.Status);
            await Expect(firstPage.Locator(".ui-workspace-shortcut")).ToHaveCountAsync(3);
            await DesignReviewCapture.SaveAsync(firstPage, "admin-overview-ar-light-desktop");
            await SignInAsync(financePage, finance.Email, finance.Key);
            Assert.Equal(403, (await financePage.GotoAsync("/Admin/Audit"))!.Status);
            Assert.Equal(403, (await financePage.GotoAsync("/Admin/Staff"))!.Status);
            await SignInAsync(noRolePage, noRole.Email, noRole.Key);
            Assert.Equal(403, (await noRolePage.GotoAsync("/Admin"))!.Status);

            await firstPage.GotoAsync("/Admin/Staff?culture=ar");
            await Expect(firstPage.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
            await Expect(firstPage.Locator("#verify-password")).ToBeVisibleAsync();
            Assert.Equal(400, await PostAsync(firstPage, finance.Id, "suspend", ""));
            Assert.Equal(400, (await firstSession.APIRequest.PostAsync("/Admin/Staff?handler=Change")).Status);
            await VerifyAsync(firstPage, first.Key);
            Assert.Equal(403, await PostAsync(firstPage, first.Id, "remove", PlatformAccess.SuperAdmin));
            clock.Advance(TimeSpan.FromMinutes(5));
            Assert.Equal(400, await PostAsync(firstPage, finance.Id, "suspend", ""));
            await VerifyAsync(firstPage, first.Key);

            auditFailure.Enabled = true;
            Assert.Equal(500, await PostAsync(firstPage, finance.Id, "deny", PlatformAccess.Home));
            auditFailure.Enabled = false;
            Assert.Equal(200, (await financePage.GotoAsync("/Admin"))!.Status);
            await Expect(financePage.Locator(".ui-workspace-shortcut")).ToHaveCountAsync(1);
            Assert.Equal(200, await PostAsync(firstPage, finance.Id, "deny", PlatformAccess.Home));
            await financePage.GotoAsync("/Admin");
            await Expect(financePage.Locator("#login-password")).ToBeVisibleAsync();
            await SignInAsync(financePage, finance.Email, finance.Key);
            Assert.Equal(403, (await financePage.GotoAsync("/Admin"))!.Status);

            Assert.Equal(200, await PostAsync(firstPage, second.Id, "assign", PlatformAccess.SuperAdmin));
            await SignInAsync(secondPage, second.Email, second.Key);
            await secondPage.GotoAsync("/Admin/Staff");
            await VerifyAsync(secondPage, second.Key);
            var concurrent = await Task.WhenAll(PostAsync(firstPage, second.Id, "suspend", ""),
                PostAsync(secondPage, first.Id, "suspend", ""));
            Assert.Contains(200, concurrent);
            Assert.Single(concurrent, status => status == 200);
            Assert.Contains(concurrent, status => status is 400 or 403);

            var survivor = concurrent[0] == 200 ? firstPage : secondPage;
            await survivor.GotoAsync("/Admin/Audit");
            await Expect(survivor.GetByRole(AriaRole.Heading, new() { Name = "Access audit log" })).ToBeVisibleAsync();
            await Expect(survivor.GetByRole(AriaRole.Heading, new() { Name = "Deny permission" })).ToHaveCountAsync(1);
            await Expect(survivor.GetByRole(AriaRole.Heading, new() { Name = "Suspend access" })).ToHaveCountAsync(1);
            Assert.DoesNotContain(Password, await survivor.ContentAsync());
            await DesignReviewCapture.SaveAsync(survivor, "admin-audit-en-light-desktop");

            var unenrolled = await CreateStaffAsync("Unenrolled staff", PlatformAccess.Finance, enroll: false);
            await using var enrollmentSession = await browser.NewContextAsync(new() { BaseURL = origin });
            var enrollPage = await enrollmentSession.NewPageAsync();
            await EnterStaffPasswordAsync(enrollPage, unenrolled.Email);
            await Expect(enrollPage.Locator("#login-password")).ToBeVisibleAsync();
            await survivor.GotoAsync("/Admin/Staff?culture=en");
            await survivor.Locator($"form[action*='Authenticator']:has(input[value='{unenrolled.Id}']) button").ClickAsync();
            var enrollmentCode = await survivor.Locator("section:has(> p > code) code").InnerTextAsync();
            await EnterStaffPasswordAsync(enrollPage, unenrolled.Email);
            await Expect(enrollPage.Locator("input[name=enrollmentCode]")).ToBeVisibleAsync();
            await enrollPage.GotoAsync("/Admin");
            await Expect(enrollPage.Locator("#login-password")).ToBeVisibleAsync();
            await EnterStaffPasswordAsync(enrollPage, unenrolled.Email);
            await enrollPage.Locator("input[name=enrollmentCode]").FillAsync(enrollmentCode);
            await enrollPage.Locator("form[action*='Start'] button").ClickAsync();
            var enrolledKey = await enrollPage.Locator("input[readonly]").InputValueAsync();
            await enrollPage.Locator("input[name=code]").FillAsync(NextCode(enrolledKey));
            await enrollPage.Locator("form[action*='Finish'] button").ClickAsync();
            await Expect(enrollPage.Locator("[data-mfa-code]")).ToHaveCountAsync(10);
            var staffRecovery = await enrollPage.Locator("[data-mfa-code]").First.InnerTextAsync();
            await EnterCredentialsAsync(enrollPage, unenrolled.Email);
            await enrollPage.Locator("details:has(input[name=recoveryCode]) > summary").ClickAsync();
            await enrollPage.Locator("input[name=recoveryCode]").FillAsync(staffRecovery);
            await enrollPage.Locator("form[action*='Recover'] button").ClickAsync();
            await Expect(enrollPage.Locator("form[action*='Start']")).ToBeVisibleAsync();
            await enrollPage.GotoAsync("/Admin");
            await Expect(enrollPage.Locator("#login-password")).ToBeVisibleAsync();
            await enrollPage.GotoAsync("/Account/TwoFactor?staff=true");
            await enrollPage.Locator("form[action*='Start'] button").ClickAsync();
            var rebound = await enrollPage.Locator("input[readonly]").InputValueAsync();
            await enrollPage.Locator("input[name=code]").FillAsync(NextCode(rebound));
            await enrollPage.Locator("form[action*='Finish'] button").ClickAsync();
            await Expect(enrollPage.Locator("[data-mfa-code]")).ToHaveCountAsync(10);
            await SignInAsync(enrollPage, unenrolled.Email, rebound);
            Assert.Equal(200, (await enrollPage.GotoAsync("/Admin"))!.Status);
            await enrollPage.GotoAsync("/Account/TwoFactor?staff=true");
            await Expect(enrollPage.Locator("button[formaction*='Disable']")).ToHaveCountAsync(0);
        }
        finally
        {
            await using var cleanup = app.Services.CreateAsyncScope();
            var users = cleanup.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            foreach (var fixture in fixtures)
                if (await users.FindByEmailAsync(fixture.Email) is { } user)
                    Assert.True((await users.DeleteAsync(user)).Succeeded);
        }

        async Task<(long Id, string Email, string Key)> CreateStaffAsync(string name, string? role = null, bool enroll = true)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            var address = $"phase251-{Guid.NewGuid():N}@example.invalid";
            var user = new RawnaqUser { Kind = UserKind.Staff, DisplayName = name,
                UserName = address, Email = address, EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            if (enroll)
            {
                Assert.True((await users.ResetAuthenticatorKeyAsync(user)).Succeeded);
                Assert.True((await users.SetTwoFactorEnabledAsync(user, true)).Succeeded);
            }
            if (role is not null)
                Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            var fixture = (user.Id, address, await users.GetAuthenticatorKeyAsync(user) ?? "");
            fixtures.Add(fixture);
            return fixture;
        }

        async Task<(long Id, string Email, string Key)> ProvisionFirstStaffAsync()
        {
            await using var scope = app.Services.CreateAsyncScope();
            var bootstrap = scope.ServiceProvider.GetRequiredService<IPlatformBootstrap>();
            var address = $"phase251-{Guid.NewGuid():N}@example.invalid";
            var prompts = 0;
            var authenticatorPrompts = 0;
            string? initialCode = null;
            string? displayedKey = null;
            var result = await bootstrap.ProvisionAsync(new PlatformBootstrapRequest(address, "First supervisor", Password,
                key =>
                {
                    if (++authenticatorPrompts == 1)
                    {
                        displayedKey = key;
                        clock.Advance(TimeSpan.FromSeconds(20));
                        return "invalid";
                    }
                    if (!string.Equals(displayedKey, key, StringComparison.Ordinal))
                        Assert.Fail("The retry changed the displayed authenticator key.");
                    using var verificationScope = app.Services.CreateScope();
                    var verificationDb = verificationScope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
                    Assert.False(verificationDb.Users.Any(user => user.Email == address));
                    return NextCode(key);
                }, () =>
                {
                    switch (++prompts)
                    {
                        case 1:
                            initialCode = ReadLocalVerificationCode(address);
                            Assert.NotNull(initialCode);
                            return "invalid";
                        case 2:
                            clock.Advance(TimeSpan.FromSeconds(31));
                            return "R";
                        case 3:
                            return initialCode;
                        default:
                            clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(19));
                            return ReadLocalVerificationCode(address);
                    }
                }), cancellation);
            Assert.Equal(PlatformAccessResult.Success, result);
            Assert.Equal(4, prompts);
            Assert.Equal(2, authenticatorPrompts);
            var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            var user = await users.FindByEmailAsync(address);
            Assert.NotNull(user);
            Assert.True(user.EmailConfirmed && user.TwoFactorEnabled);
            var fixture = (user.Id, address, (await users.GetAuthenticatorKeyAsync(user))!);
            if (!string.Equals(displayedKey, fixture.Item3, StringComparison.Ordinal))
                Assert.Fail("The protected authenticator key did not round-trip.");
            fixtures.Add(fixture);
            return fixture;
        }
    }

    private static string? ReadLocalVerificationCode(string recipient)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rawnaq", "VerificationMail");
        foreach (var message in Directory.EnumerateFiles(directory, "*.txt"))
        {
            if (!string.Equals(File.ReadLines(message).FirstOrDefault(), recipient, StringComparison.Ordinal))
                continue;
            var match = Regex.Match(File.ReadAllText(message), "\\b[A-F0-9]{16}\\b");
            File.Delete(message);
            return match.Success ? match.Value : null;
        }
        return null;
    }

    private static async Task EnterCredentialsAsync(IPage page, string email)
    {
        await EnterStaffPasswordAsync(page, email);
        await Expect(page.Locator("#Code")).ToBeVisibleAsync();
    }

    private static async Task EnterStaffPasswordAsync(IPage page, string email)
    {
        await page.GotoAsync("/Admin/Login?culture=en");
        await page.Locator("#Input_Email").FillAsync(email);
        await page.Locator("#login-password").FillAsync(Password);
        await page.Locator("form:has(#login-password) button[type=submit]").ClickAsync();
    }

    private async Task SignInAsync(IPage page, string email, string key)
    {
        await EnterCredentialsAsync(page, email);
        await page.Locator("#Code").FillAsync(NextCode(key));
        await page.Locator("form:has(#Code) button[type=submit]").ClickAsync();
        await Expect(page.Locator("#Code")).ToHaveCountAsync(0);
    }

    private async Task VerifyAsync(IPage page, string key)
    {
        await page.GotoAsync("/Admin/Staff");
        await page.Locator("#verify-password").FillAsync(Password);
        await page.Locator("#verify-code").FillAsync(NextCode(key));
        await page.Locator("form:has(#verify-password) button[type=submit]").ClickAsync();
        await Expect(page.Locator("#verify-password")).ToHaveCountAsync(0);
    }

    private string NextCode(string key)
    {
        if (!usedCodes.TryGetValue(key, out var used))
            usedCodes[key] = used = [];
        return SessionBrowserTests.NextAuthenticatorCode(key, used);
    }

    private static Task<int> PostAsync(IPage page, long target, string action, string value) =>
        page.EvaluateAsync<int>("""
            async ({ target, action, value }) => {
                const formElement = document.querySelector('form:has(#verify-password), form:has(input[name="Input.TargetId"])');
                const token = formElement?.querySelector('input[name=__RequestVerificationToken]')?.value;
                const form = new URLSearchParams({
                    '__RequestVerificationToken': token, 'Input.TargetId': target,
                    'Input.Action': action, 'Input.Value': value, 'Input.Reason': 'AccessReview'
                });
                const response = await fetch('/Admin/Staff?handler=Change&culture=en', { method: 'POST', body: form });
                if (response.redirected && new URL(response.url).pathname.toLowerCase() === '/admin/login') return 403;
                return response.status;
            }
            """, new { target, action, value });

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan elapsed) => now += elapsed;
    }

    private sealed class AuditFailure : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context!.ChangeTracker.Entries().Any(entry =>
                entry.State == EntityState.Added && entry.Metadata.ClrType.Name == "PlatformAuditRecord"))
                throw new InvalidOperationException("Synthetic audit failure.");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
