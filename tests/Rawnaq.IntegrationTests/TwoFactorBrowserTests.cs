using System.Net;
using Microsoft.AspNetCore.Hosting;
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
public sealed class TwoFactorBrowserTests
{
    private const string Password = "disposable authenticator browser passphrase";
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact(Skip = "Dedicated isolated MySQL credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task MerchantEnrollsRecoversAndDisablesMfaWithRealBrowserAndMySql()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        await using var ddl = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(migration.ConnectionString).Options);
        var names = ddl.Database.GetMigrations().ToArray();
        var factor = names.Single(name => name.EndsWith("_TwoFactorAuthentication", StringComparison.Ordinal));
        var prior = names[Array.IndexOf(names, factor) - 1];
        var migrator = ddl.GetService<IMigrator>();
        await migrator.MigrateAsync(factor, cancellation);
        await migrator.MigrateAsync(prior, cancellation);
        Assert.DoesNotContain(factor, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
        await migrator.MigrateAsync(factor, cancellation);
        Assert.Contains(factor, await ddl.Database.GetAppliedMigrationsAsync(cancellation));
        await migrator.MigrateAsync(cancellationToken: cancellation);

        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(channel is not null || File.Exists(playwright.Chromium.ExecutablePath), "Chromium is required.");
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = channel });
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString }));
        });
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
        var email = $"factor-{Guid.NewGuid():N}@example.invalid";
        var user = new RawnaqUser { Kind = UserKind.Merchant, DisplayName = "MFA fixture",
            Email = email, UserName = email, EmailConfirmed = true };
        var account = new Account();
        ddl.Add(account);
        await ddl.SaveChangesAsync(cancellation);
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        try
        {
            await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                VALUES ({account.Id}, {user.Id}, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6))
                """, cancellation);
            var options = new BrowserNewContextOptions { BaseURL = client.BaseAddress!.AbsoluteUri,
                ViewportSize = new() { Width = 390, Height = 844 }, ColorScheme = ColorScheme.Dark };
            await using var firstSession = await browser.NewContextAsync(options);
            await using var secondSession = await browser.NewContextAsync(options);
            await using var thirdSession = await browser.NewContextAsync(options);
            var first = await firstSession.NewPageAsync();
            var second = await secondSession.NewPageAsync();
            var third = await thirdSession.NewPageAsync();
            await EnterPasswordAsync(first);
            await first.GotoAsync("/Account/TwoFactor?culture=ar");
            await Expect(first.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
            await Expect(first.Locator("html")).ToHaveAttributeAsync("data-theme", "system");
            foreach (var (width, theme) in new[] { (390, "light"), (820, "dark"), (1440, "system") })
            {
                await first.SetViewportSizeAsync(width, 900);
                await first.Locator("#theme").SelectOptionAsync(theme);
                await first.Locator("form:has(#theme) button[type=submit]").ClickAsync();
                await Expect(first.Locator("html")).ToHaveAttributeAsync("data-theme", theme);
                Assert.True(await first.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await first.SetViewportSizeAsync(390, 844);
            Assert.Equal(404, (await firstSession.APIRequest.GetAsync("/Account/TwoFactor?handler=Qr")).Status);
            await first.Locator("input[name=password]").FillAsync(Password);
            await SubmitAsync(first, "Start");
            var key = await first.Locator("input[readonly]").InputValueAsync();
            var qr = await firstSession.APIRequest.GetAsync("/Account/TwoFactor?handler=Qr");
            Assert.Equal(200, qr.Status);
            Assert.Equal("image/png", qr.Headers["content-type"]);
            Assert.Contains("no-store", qr.Headers["cache-control"]);
            Assert.Equal(404, (await thirdSession.APIRequest.GetAsync("/Account/TwoFactor?handler=Qr")).Status);
            await first.Locator("input[name=code]").FillAsync(SessionBrowserTests.AuthenticatorCode(key, -5));
            await SubmitAsync(first, "Finish");
            await Expect(first.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
            var used = new HashSet<string>();
            await first.Locator("input[name=code]").FillAsync(SessionBrowserTests.NextAuthenticatorCode(key, used));
            await SubmitAsync(first, "Finish");
            await Expect(first.Locator("[data-mfa-code]")).ToHaveCountAsync(10);
            var initialCodes = await first.Locator("[data-mfa-code]").AllTextContentsAsync();
            Assert.Equal(10, initialCodes.Distinct().Count());
            var download = await first.RunAndWaitForDownloadAsync(() => first.Locator("[data-mfa-download]").ClickAsync());
            Assert.Equal("rawnaq-recovery-codes.txt", download.SuggestedFilename);
            var downloaded = await File.ReadAllLinesAsync(await download.PathAsync(), cancellation);
            Assert.True(initialCodes.SequenceEqual(downloaded), "The downloaded recovery codes should match the one-time display.");
            await download.DeleteAsync();
            Assert.Equal(10, await RecoveryCountAsync());
            Assert.True(await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM AspNetUserTokens WHERE UserId={user.Id}
                AND Name='AuthenticatorKey' AND Value LIKE 'protected:v1:%'
                """).SingleAsync(cancellation) == 1);
            await first.GotoAsync("/Account/TwoFactor");
            await Expect(first.Locator("[data-mfa-code]")).ToHaveCountAsync(0);

            await EnterPasswordAsync(first);
            await EnterPasswordAsync(second);
            var loginCode = SessionBrowserTests.NextAuthenticatorCode(key, used);
            await Task.WhenAll(VerifyAsync(first, loginCode), VerifyAsync(second, loginCode));
            var winner = new[] { first, second }.Single(page => !page.Url.Contains("/Account/Challenge", StringComparison.OrdinalIgnoreCase));
            await winner.GotoAsync("/Account/TwoFactor");
            await winner.Locator("input[name=password]").FillAsync(Password);
            await winner.Locator("input[name=code]").FillAsync(SessionBrowserTests.NextAuthenticatorCode(key, used));
            await SubmitAsync(winner, "Regenerate");
            await Expect(winner.Locator("[data-mfa-code]")).ToHaveCountAsync(10);
            var replacement = await winner.Locator("[data-mfa-code]").First.InnerTextAsync();

            await EnterPasswordAsync(third);
            await RecoverAsync(third, initialCodes[0]);
            await Expect(third.Locator("#Code")).ToBeVisibleAsync();
            var other = ReferenceEquals(winner, first) ? second : first;
            await EnterPasswordAsync(other);
            await Task.WhenAll(RecoverAsync(third, replacement), RecoverAsync(other, replacement));
            var recovery = new[] { third, other }.Single(page => page.Url.Contains("/Account/TwoFactor", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(9, await RecoveryCountAsync());
            await winner.GotoAsync("/Account/Sessions");
            await Expect(winner.Locator("#login-password")).ToBeVisibleAsync();
            await recovery.GotoAsync("/Account/Sessions");
            await Expect(recovery.Locator("#login-password")).ToBeVisibleAsync();
            await recovery.GotoAsync("/Account/TwoFactor?culture=en");
            await SubmitAsync(recovery, "Start");
            var newKey = await recovery.Locator("input[readonly]").InputValueAsync();
            Assert.NotEqual(key, newKey);
            var newUsed = new HashSet<string>();
            await recovery.Locator("input[name=code]").FillAsync(SessionBrowserTests.NextAuthenticatorCode(newKey, newUsed));
            await SubmitAsync(recovery, "Finish");
            await Expect(recovery.Locator("[data-mfa-code]")).ToHaveCountAsync(10);
            await EnterPasswordAsync(recovery);
            await VerifyAsync(recovery, SessionBrowserTests.NextAuthenticatorCode(newKey, newUsed));

            await using var expiredChallengeSession = await browser.NewContextAsync(options);
            var challenge = await expiredChallengeSession.NewPageAsync();
            await EnterPasswordAsync(challenge);
            var currentCodes = Enumerable.Range(-5, 11)
                .Select(offset => SessionBrowserTests.AuthenticatorCode(newKey, offset)).ToHashSet();
            var incorrectCode = Enumerable.Range(0, 100).Select(value => value.ToString("D6"))
                .First(value => !currentCodes.Contains(value));
            for (var attempt = 0; attempt < 3; attempt++)
            {
                await Expect(challenge.Locator("#Code")).ToBeVisibleAsync();
                await VerifyAsync(challenge, incorrectCode);
            }
            await Expect(challenge.Locator("#login-password")).ToBeVisibleAsync();

            await recovery.GotoAsync("/Account/TwoFactor");
            await recovery.Locator("input[name=password]").FillAsync(Password);
            await recovery.Locator("input[name=code]").FillAsync(SessionBrowserTests.NextAuthenticatorCode(newKey, newUsed));
            await recovery.Locator("button[formaction*='Disable']").ClickAsync();
            await Expect(recovery.Locator("#login-password")).ToBeVisibleAsync();
            Assert.Equal(0, await RecoveryCountAsync());
            await EnterPasswordAsync(recovery);
            await Expect(recovery.Locator("#Code")).ToHaveCountAsync(0);
            Assert.Equal(1, await ddl.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM TwoFactorAudit WHERE UserId={user.Id} AND Action='Rebound'
                """).SingleAsync(cancellation));

            // Verify offline compatibility with the previous unprotected token format.
            await ddl.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO AspNetUserTokens (UserId, LoginProvider, Name, Value)
                VALUES ({user.Id}, '[AspNetUserStore]', 'AuthenticatorKey', {key})
                """, cancellation);
            await using var maintenance = app.Services.CreateAsyncScope();
            var bootstrap = maintenance.ServiceProvider.GetRequiredService<IPlatformBootstrap>();
            Assert.Equal(1, await bootstrap.SealExistingAuthenticatorsAsync(cancellation));
            Assert.Equal(0, await bootstrap.SealExistingAuthenticatorsAsync(cancellation));
            var sealedUsers = maintenance.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            var migratedUser = await sealedUsers.FindByIdAsync(user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.NotNull(migratedUser);
            Assert.True(key == await sealedUsers.GetAuthenticatorKeyAsync(migratedUser), "Sealing preserves the authenticator.");
        }
        finally
        {
            await ddl.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM MerchantMemberships WHERE AccountId={account.Id}", cancellation);
            await ddl.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM TwoFactorAudit WHERE UserId={user.Id}", cancellation);
            await ddl.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM AspNetUsers WHERE Id={user.Id}", cancellation);
            await ddl.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM Accounts WHERE Id={account.Id}", cancellation);
        }

        Task<long> RecoveryCountAsync() => ddl.Database.SqlQuery<long>(
            $"SELECT COUNT(*) AS Value FROM TwoFactorRecoveryCodes WHERE UserId={user.Id}").SingleAsync(cancellation);

        async Task EnterPasswordAsync(IPage page)
        {
            await page.GotoAsync("/Account/Login?culture=en");
            await page.Locator("#Input_Email").FillAsync(email);
            await page.Locator("#login-password").FillAsync(Password);
            await page.Locator("form:has(#login-password) button[type=submit]").ClickAsync();
        }
    }

    private static Task SubmitAsync(IPage page, string handler) =>
        page.Locator($"form[action*='{handler}'] button[type=submit]:not([formaction])").ClickAsync();

    private static async Task VerifyAsync(IPage page, string code)
    {
        await page.Locator("#Code").FillAsync(code);
        await page.Locator("form:has(#Code) button[type=submit]").ClickAsync();
    }

    private static async Task RecoverAsync(IPage page, string code)
    {
        if (!await page.Locator("input[name=recoveryCode]").IsVisibleAsync())
            await page.Locator("details:has(input[name=recoveryCode]) > summary").ClickAsync();
        await page.Locator("input[name=recoveryCode]").FillAsync(code);
        await SubmitAsync(page, "Recover");
    }
}
