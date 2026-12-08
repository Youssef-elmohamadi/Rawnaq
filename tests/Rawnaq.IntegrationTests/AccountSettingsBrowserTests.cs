using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using static Microsoft.Playwright.Assertions;
using static Rawnaq.IntegrationTests.RegistrationDatabaseTests;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class AccountSettingsBrowserTests
{
    private const string Password = "disposable account settings passphrase";
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact(Skip = "Dedicated isolated MySQL credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task SettingsEmailMembershipsAndDeletionUseTheRealApplication()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        await using var ddl = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(migration.ConnectionString).Options);
        var names = ddl.Database.GetMigrations().ToArray();
        var latest = names.Single(name => name.EndsWith("_AccountSettingsAndDeletion", StringComparison.Ordinal));
        var prior = names[Array.IndexOf(names, latest) - 1];
        var migrator = ddl.GetService<IMigrator>();
        await migrator.MigrateAsync(latest, cancellation);
        await migrator.MigrateAsync(prior, cancellation);
        Assert.DoesNotContain(latest, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
        await migrator.MigrateAsync(latest, cancellation);
        Assert.Contains(latest, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
        await ddl.Database.MigrateAsync(cancellation);
        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(channel is not null || File.Exists(playwright.Chromium.ExecutablePath), "Chromium is required.");
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = channel });
        var clock = new SettingsClock();
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString }));
            host.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock));
        });
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
        var owner = await CreateAsync(UserKind.Merchant);
        var member = await CreateAsync(UserKind.Merchant);
        var admin = await CreateAsync(UserKind.Staff);
        Assert.True((await users.AddToRoleAsync(admin, PlatformAccess.SuperAdmin)).Succeeded);
        Assert.True((await users.ResetAuthenticatorKeyAsync(admin)).Succeeded);
        Assert.True((await users.SetTwoFactorEnabledAsync(admin, true)).Succeeded);
        var adminKey = (await users.GetAuthenticatorKeyAsync(admin))!;
        var first = new Account();
        var second = new Account();
        ddl.AddRange(first, second);
        await ddl.SaveChangesAsync(cancellation);
        var oldEmail = member.Email!;
        var newEmail = Address();
        try
        {
            await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc) VALUES
                    ({first.Id}, {owner.Id}, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({second.Id}, {owner.Id}, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({first.Id}, {member.Id}, 2, 1, 0, 0, 1, UTC_TIMESTAMP(6)),
                    ({second.Id}, {member.Id}, 5, 1, 0, 0, 1, UTC_TIMESTAMP(6));
                INSERT INTO PasswordRecoveryRequests (UserId, Digest, SecurityStamp, RequestedAtUtc, ExpiresAtUtc)
                VALUES ({member.Id}, {Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))},
                    {member.SecurityStamp}, UTC_TIMESTAMP(6), DATE_ADD(UTC_TIMESTAMP(6), INTERVAL 30 MINUTE));
                """, cancellation);

            var options = new BrowserNewContextOptions { BaseURL = client.BaseAddress!.AbsoluteUri, ViewportSize = new() { Width = 390, Height = 844 } };
            await using var memberBrowser = await browser.NewContextAsync(options);
            await using var ownerBrowser = await browser.NewContextAsync(options);
            await using var adminBrowser = await browser.NewContextAsync(options);
            await using var linkBrowser = await browser.NewContextAsync(options);
            await using var otherLinkBrowser = await browser.NewContextAsync(options);
            var memberPage = await memberBrowser.NewPageAsync();
            var ownerPage = await ownerBrowser.NewPageAsync();
            var adminPage = await adminBrowser.NewPageAsync();
            var linkPage = await linkBrowser.NewPageAsync();
            var otherLinkPage = await otherLinkBrowser.NewPageAsync();
            await LoginAsync(memberPage, oldEmail);
            await memberPage.GotoAsync("/Account/Settings");
            await memberPage.Locator("input[name=name]").FillAsync("Updated display name");
            await memberPage.Locator("select[name=locale]").SelectOptionAsync("ar");
            await memberPage.Locator("form[action*='Profile'] select[name=theme]").SelectOptionAsync("dark");
            await memberPage.Locator("input[value='Email.Batch']").UncheckAsync();
            await SubmitAsync(memberPage, "Profile");
            await Expect(memberPage.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
            await Expect(memberPage.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
            Assert.Equal("Updated display name", await memberPage.Locator("input[name=name]").InputValueAsync());
            Assert.False(await memberPage.Locator("input[value='Email.Batch']").IsCheckedAsync());
            Assert.True(await memberPage.Locator("input[value='InApp.Batch']").IsCheckedAsync());
            foreach (var (width, theme) in new[] { (390, "dark"), (820, "light"), (1440, "system") })
            {
                await memberPage.SetViewportSizeAsync(width, 900);
                await memberPage.Locator("#theme").SelectOptionAsync(theme);
                await memberPage.Locator("form:has(#theme) button[type=submit]").ClickAsync();
                await Expect(memberPage.Locator("html")).ToHaveAttributeAsync("data-theme", theme);
                var renderedWidth = await memberPage.EvaluateAsync<int>("document.documentElement.scrollWidth");
                Assert.True(renderedWidth <= width, $"The {theme} settings page measured {renderedWidth}px at a {width}px viewport.");
            }

            await memberPage.GotoAsync("/Account/Settings?culture=en");
            var deliveriesBefore = await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM AccountEmailDeliveries
                """).SingleAsync(cancellation);
            await memberPage.Locator("input[name=email]").FillAsync(owner.Email!);
            await memberPage.Locator("form[action*='Email'] input[name=password]").FillAsync(Password);
            await SubmitAsync(memberPage, "Email");
            await Expect(memberPage.GetByText("Check the new address", new() { Exact = false })).ToBeVisibleAsync();
            Assert.Equal(0, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM EmailChangeRequests WHERE UserId={member.Id}
                """).SingleAsync(cancellation));
            Assert.Equal(deliveriesBefore, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM AccountEmailDeliveries
                """).SingleAsync(cancellation));
            await memberPage.Locator("input[name=email]").FillAsync(newEmail);
            await memberPage.Locator("form[action*='Email'] input[name=password]").FillAsync(Password);
            await SubmitAsync(memberPage, "Email");
            await Expect(memberPage.GetByText("Check the new address", new() { Exact = false })).ToBeVisibleAsync();
            await Expect(memberPage.GetByText(oldEmail, new() { Exact = true })).ToBeVisibleAsync();
            var message = await ReadMailAsync(newEmail, cancellation);
            var link = new Uri(message[^1]);
            Assert.Equal(client.BaseAddress.Authority, link.Authority);
            foreach (var page in new[] { linkPage, otherLinkPage })
            {
                await page.GotoAsync(link.AbsoluteUri);
                await Expect(page.Locator("form[action*='handler=Confirm']")).ToBeVisibleAsync();
            }
            await Task.WhenAll(SubmitAsync(linkPage, "Confirm"), SubmitAsync(otherLinkPage, "Confirm"));
            Assert.Single(await Task.WhenAll(new[] { linkPage, otherLinkPage }.Select(page =>
                page.GetByText("Your email address has changed.", new() { Exact = false }).CountAsync())), count => count == 1);
            Assert.Contains("تغيّر بريد حسابك.", (await ReadMailAsync(oldEmail, cancellation))[2], StringComparison.Ordinal);
            await memberPage.GotoAsync("/Account/Settings");
            await Expect(memberPage.Locator("#login-password")).ToBeVisibleAsync();
            Assert.Equal(1, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM PasswordRecoveryRequests WHERE UserId={member.Id} AND ClosedAtUtc IS NOT NULL
                """).SingleAsync(cancellation));
            await LoginAsync(memberPage, oldEmail);
            await Expect(memberPage.Locator("#login-password")).ToBeVisibleAsync();
            await LoginAsync(memberPage, newEmail);

            await memberPage.GotoAsync($"/Account/TenantSettings/{first.Id}?culture=en");
            await Expect(memberPage.Locator("form[action*='Leave']")).ToBeVisibleAsync();
            await SubmitAsync(memberPage, "Leave");
            await Expect(memberPage.Locator("#login-password")).ToBeVisibleAsync();
            await LoginAsync(memberPage, newEmail);
            Assert.Equal(404, (await memberBrowser.APIRequest.GetAsync($"/Account/TenantSettings/{first.Id}?culture=en")).Status);
            Assert.Equal(404, (await memberBrowser.APIRequest.GetAsync($"/Account/TenantSettings/{first.Id}?tenantId={second.Id}")).Status);
            Assert.Equal(200, (await memberPage.GotoAsync($"/Account/TenantSettings/{second.Id}?culture=en"))!.Status);

            await LoginAsync(ownerPage, owner.Email!);
            await ownerPage.GotoAsync($"/Account/TenantSettings/{first.Id}?culture=en");
            await Expect(ownerPage.Locator("form[action*='Leave']")).ToHaveCountAsync(0);
            await ownerPage.Locator("form[action*='Rename'] input[name=name]").FillAsync("Updated merchant name");
            await SubmitAsync(ownerPage, "Rename");
            await Expect(ownerPage.Locator("form[action*='Rename'] input[name=name]")).ToHaveValueAsync("Updated merchant name");
            await SubmitDeletionAsync(ownerPage);
            await Expect(ownerPage.GetByText("Deletion requested.", new() { Exact = false })).ToBeVisibleAsync();
            Assert.False(await AllowsConsumptionAsync(ownerBrowser, first.Id));
            Assert.True(await AllowsConsumptionAsync(ownerBrowser, second.Id));
            await SubmitDeletionAsync(ownerPage);
            await Expect(ownerPage.GetByText("Deletion requested.", new() { Exact = false })).ToHaveCountAsync(0);
            Assert.True(await AllowsConsumptionAsync(ownerBrowser, first.Id));
            await SubmitDeletionAsync(ownerPage);
            await ownerPage.GotoAsync("/Account/Settings?culture=en");
            await SubmitDeletionAsync(ownerPage);
            await Expect(ownerPage.GetByText("We couldn’t change the deletion request.", new() { Exact = false })).ToBeVisibleAsync();

            await memberPage.GotoAsync("/Account/Settings?culture=en");
            await SubmitDeletionAsync(memberPage);
            await Expect(memberPage.GetByText("Deletion requested.", new() { Exact = false })).ToBeVisibleAsync();
            await SubmitDeletionAsync(memberPage);
            await Expect(memberPage.GetByText("Deletion requested.", new() { Exact = false })).ToHaveCountAsync(0);
            await SubmitDeletionAsync(memberPage);

            var knownCodes = new HashSet<string>();
            await LoginAsync(adminPage, admin.Email!, staff: true);
            await adminPage.Locator("#Code").FillAsync(SessionBrowserTests.NextAuthenticatorCode(adminKey, knownCodes));
            await adminPage.Locator("form:has(#Code) button[type=submit]").ClickAsync();
            await adminPage.GotoAsync("/Account/Settings?culture=en");
            await adminPage.Locator("input[name=email]").FillAsync(Address());
            await adminPage.Locator("form[action*='Email'] input[name=password]").FillAsync(Password);
            await adminPage.Locator("form[action*='Email'] input[name=code]").FillAsync(SessionBrowserTests.AuthenticatorCode(adminKey, -10));
            await SubmitAsync(adminPage, "Email");
            await Expect(adminPage.GetByText("We couldn’t complete the email change.", new() { Exact = false })).ToBeVisibleAsync();
            await adminPage.Locator("form[action*='Deletion'] input[name=code]").FillAsync(
                SessionBrowserTests.NextAuthenticatorCode(adminKey, knownCodes));
            await SubmitDeletionAsync(adminPage);
            await Expect(adminPage.GetByText("We couldn’t change the deletion request.", new() { Exact = false })).ToBeVisibleAsync();

            clock.Advance(TimeSpan.FromDays(14));
            await LoginAsync(memberPage, newEmail);
            await memberPage.GotoAsync("/Account/Settings?culture=en");
            await Expect(memberPage.GetByText("Final processing is awaiting policy approval.", new() { Exact = false })).ToBeVisibleAsync();
            await Expect(memberPage.Locator("form[action*='Profile'], form[action*='Email'], form[action*='Deletion']")).ToHaveCountAsync(0);
            var heldDeletionPost = await memberPage.EvaluateAsync<string>("""
                async password => {
                    const antiforgery = document.querySelector("form[action*='Logout'] input[name=__RequestVerificationToken]").value;
                    const response = await fetch("/Account/Settings?handler=Deletion&culture=en", {
                        method: "POST",
                        body: new URLSearchParams({ __RequestVerificationToken: antiforgery, cancel: "true", password })
                    });
                    return response.url;
                }
                """, Password);
            Assert.Equal("/AccessDenied", new Uri(heldDeletionPost).AbsolutePath);
            await memberPage.GotoAsync("/Account/Sessions?culture=en");
            await memberPage.ReloadAsync();
            await Expect(memberPage.GetByText("Final processing is awaiting policy approval.", new() { Exact = false })).ToBeVisibleAsync();
            await LoginAsync(ownerPage, owner.Email!);
            await ownerPage.GotoAsync($"/Account/TenantSettings/{first.Id}?culture=en");
            await Expect(ownerPage.GetByText("Final processing is awaiting policy approval.", new() { Exact = false })).ToBeVisibleAsync();
            await Expect(ownerPage.Locator("form[action*='Rename'], form[action*='Deletion']")).ToHaveCountAsync(0);
            Assert.False(await AllowsConsumptionAsync(ownerBrowser, first.Id));
            var heldTeam = await ownerBrowser.APIRequest.GetAsync($"/Account/Team/{first.Id}?culture=en", new() { MaxRedirects = 0 });
            Assert.Equal(302, heldTeam.Status);
            Assert.StartsWith("/AccessDenied", heldTeam.Headers["location"], StringComparison.Ordinal);
            Assert.Equal(200, (await ownerBrowser.APIRequest.GetAsync($"/Account/Team/{second.Id}?culture=en")).Status);
            Assert.Equal(2, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM Accounts WHERE Id IN ({first.Id},{second.Id}) AND IsActive=1
                """).SingleAsync(cancellation));
            Assert.Equal(1, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM MerchantMemberships WHERE UserId={member.Id} AND IsActive=1
                """).SingleAsync(cancellation));
            Assert.Equal(1, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM AuditLog WHERE ActorId={member.Id} AND Action='EmailChanged'
                """).SingleAsync(cancellation));
        }
        finally
        {
            await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM AccountDeletionRequests WHERE RequestedBy IN ({owner.Id},{member.Id},{admin.Id});
                DELETE FROM MerchantTeamAudit WHERE AccountId IN ({first.Id},{second.Id});
                DELETE FROM AuditLog WHERE ActorId IN ({owner.Id},{member.Id},{admin.Id});
                DELETE FROM MerchantMemberships WHERE AccountId IN ({first.Id},{second.Id});
                DELETE FROM AspNetUsers WHERE Id IN ({owner.Id},{member.Id},{admin.Id});
                DELETE FROM Accounts WHERE Id IN ({first.Id},{second.Id});
                """, cancellation);
        }

        async Task<RawnaqUser> CreateAsync(UserKind kind)
        {
            var email = Address();
            var user = new RawnaqUser { Email = email, UserName = email, EmailConfirmed = true,
                DisplayName = "Settings fixture", Kind = kind };
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            return user;
        }

        async Task<bool> AllowsConsumptionAsync(IBrowserContext browserContext, long accountId)
        {
            await using var read = app.Services.CreateAsyncScope();
            var accessor = read.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var cookie = Assert.Single(await browserContext.CookiesAsync(), value => value.Name == "__Host-Rawnaq.Identity");
            var context = new DefaultHttpContext { RequestServices = read.ServiceProvider, RequestAborted = cancellation };
            context.Request.Scheme = "https";
            context.Request.Headers.Cookie = $"{cookie.Name}={cookie.Value}";
            accessor.HttpContext = context;
            try
            {
                var ticket = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
                Assert.True(ticket.Succeeded);
                context.User = ticket.Principal!;
                return await read.ServiceProvider.GetRequiredService<IMerchantTeam>()
                    .AllowsAsync(accountId, MerchantPermission.Consume, cancellation);
            }
            finally { accessor.HttpContext = null; }
        }
    }

    private static string Address() => $"settings-{Guid.NewGuid():N}@example.invalid";

    private static async Task LoginAsync(IPage page, string email, bool staff = false)
    {
        await page.GotoAsync(staff ? "/Admin/Login?culture=en" : "/Account/Login?culture=en");
        await page.Locator("#Input_Email").FillAsync(email);
        await page.Locator("#login-password").FillAsync(Password);
        await page.Locator("form:has(#login-password) button[type=submit]").ClickAsync();
    }

    private static Task SubmitAsync(IPage page, string handler) =>
        page.Locator($"form[action*='handler={handler}'] button[type=submit]").ClickAsync();

    private static async Task SubmitDeletionAsync(IPage page)
    {
        await page.Locator("form[action*='handler=Deletion'] input[name=password]").FillAsync(Password);
        await SubmitAsync(page, "Deletion");
    }

    private static async Task<string[]> ReadMailAsync(string recipient, CancellationToken cancellationToken)
    {
        var mailbox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rawnaq", "VerificationMail");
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
        throw new TimeoutException("The local mailbox did not receive the expected notification.");
    }

    private sealed class SettingsClock : TimeProvider
    {
        private DateTimeOffset time = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => time;
        public void Advance(TimeSpan duration) => time += duration;
    }
}
