using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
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
public sealed class SessionBrowserTests
{
    private const string IdentityCookie = "__Host-Rawnaq.Identity";
    private const string Password = "a disposable browser passphrase";
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact(Skip = "Dedicated runtime and migration credentials for rawnaq_identity_test are required.",
        SkipUnless = nameof(HasIsolatedConnections))]
    public async Task LiveSignInRevocationAndStaffMfaWorkWithMySql()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        Assert.NotEqual(runtime.UserID, migration.UserID);
        var clock = new SessionClock();
        await using var admin = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(migration.ConnectionString).Options);
        var previous = admin.Database.GetMigrations().Single(value => value.EndsWith("_RegistrationAndEmailVerification", StringComparison.Ordinal));
        var latest = admin.Database.GetMigrations().Single(value => value.EndsWith("_ServerAccountSessions", StringComparison.Ordinal));
        var migrator = admin.GetService<IMigrator>();
        await migrator.MigrateAsync(latest, cancellation);
        Assert.Contains(latest, await admin.Database.GetAppliedMigrationsAsync(cancellation));
        await migrator.MigrateAsync(previous, cancellation);
        Assert.DoesNotContain(latest, await admin.Database.GetAppliedMigrationsAsync(cancellation));
        Assert.Equal(0, await admin.Database.SqlQueryRaw<long>(
            "SELECT COUNT(*) AS Value FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = 'AccountSessions'")
            .SingleAsync(cancellation));
        await migrator.MigrateAsync(latest, cancellation);
        Assert.Contains(latest, await admin.Database.GetAppliedMigrationsAsync(cancellation));

        await migrator.MigrateAsync(cancellationToken: cancellation);
        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed.");
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = string.IsNullOrWhiteSpace(channel) ? "chromium" : channel
        });
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString }));
            host.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock));
        });
        app.UseKestrel(0);
        using var client = app.CreateClient();
        var origin = client.BaseAddress!.AbsoluteUri;
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
        var db = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
        var fixtures = new List<RawnaqUser>();
        var fixtureAccounts = new List<long>();

        async Task<RawnaqUser> CreateUserAsync(UserKind kind, bool confirmed = true, bool active = true)
        {
            var address = $"phase23-{Guid.NewGuid():N}@example.invalid";
            var user = new RawnaqUser
            {
                Kind = kind, Email = address, UserName = address, DisplayName = "Session test",
                EmailConfirmed = confirmed, IsActive = active
            };
            var account = kind == UserKind.Merchant ? new Account() : null;
            if (account is not null)
                db.Accounts.Add(account);
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            if (account is not null)
            {
                fixtureAccounts.Add(account.Id);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                    VALUES ({account.Id}, {user.Id}, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6))
                    """, cancellation);
            }
            fixtures.Add(user);
            return user;
        }

        async Task LoginAsync(IPage page, string address, string path = "/Account/Login?culture=en",
            string password = Password, bool remember = false)
        {
            await page.GotoAsync(path);
            await page.Locator("#Input_Email").FillAsync(address);
            await page.Locator("#login-password").FillAsync(password);
            if (remember)
                await page.Locator("#Input_Remember").CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        }

        async Task ExpectSignedOutAsync(IPage page)
        {
            await page.GotoAsync("/Account/Sessions");
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Merchant sign-in" })).ToBeVisibleAsync();
        }

        var screenshots = Environment.GetEnvironmentVariable("RAWNAQ_SESSION_SCREENSHOTS");
        try
        {
            var merchant = await CreateUserAsync(UserKind.Merchant);
            var other = await CreateUserAsync(UserKind.Merchant);
            var staff = await CreateUserAsync(UserKind.Staff);
            Assert.True((await users.ResetAuthenticatorKeyAsync(staff)).Succeeded);
            Assert.True((await users.SetTwoFactorEnabledAsync(staff, true)).Succeeded);
            Assert.True((await users.AddToRoleAsync(staff, PlatformAccess.Support)).Succeeded);
            var staffKey = await users.GetAuthenticatorKeyAsync(staff);
            Assert.False(string.IsNullOrEmpty(staffKey));
            var staffWithoutMfa = await CreateUserAsync(UserKind.Staff);
            var pending = await CreateUserAsync(UserKind.Merchant, confirmed: false);
            var stopped = await CreateUserAsync(UserKind.Merchant, active: false);
            var locked = await CreateUserAsync(UserKind.Merchant);

            await using var primary = await browser.NewContextAsync(new() { BaseURL = origin });
            var page = await primary.NewPageAsync();
            await VerifyLoginUiAsync(page, screenshots);
            await LoginAsync(page, merchant.Email!, "/Account/Login?culture=en&returnUrl=%2F%2Fexample.invalid%2F", remember: true);
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Your sessions" })).ToBeVisibleAsync();
            var primaryCookie = Assert.Single(await primary.CookiesAsync(), cookie => cookie.Name == IdentityCookie);
            Assert.True(primaryCookie.Secure && primaryCookie.HttpOnly && primaryCookie.SameSite == SameSiteAttribute.Lax);
            Assert.True(primaryCookie.Expires > 0);
            await CaptureAsync(page, screenshots, "merchant-sessions-en");
            var primaryId = await page.Locator("input[name=id]").First.GetAttributeAsync("value");
            Assert.NotNull(primaryId);
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM AccountSessions WHERE UserId = {merchant.Id} AND CHAR_LENGTH(SecretHash) = 64 AND TIMESTAMPDIFF(SECOND, CreatedAtUtc, ExpiresAtUtc) = 28800")
                .SingleAsync(cancellation));
            Assert.Equal(400, (await primary.APIRequest.PostAsync("/Account/Logout")).Status);
            Assert.Equal(405, (await primary.APIRequest.GetAsync("/Account/Logout")).Status);
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
            await ExpectSignedOutAsync(page);
            using (var replayClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
            using (var replay = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(origin), "/Account/Sessions")))
            {
                replay.Headers.Add("Cookie", $"{IdentityCookie}={primaryCookie.Value}");
                using var replayResult = await replayClient.SendAsync(replay, cancellation);
                Assert.Equal(HttpStatusCode.Redirect, replayResult.StatusCode);
                Assert.Contains("/Account/Login", replayResult.Headers.Location!.OriginalString);
            }
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM AccountSessions WHERE UserId = {merchant.Id} AND RevokedAtUtc IS NOT NULL")
                .SingleAsync(cancellation));

            await LoginAsync(page, merchant.Email!);
            Assert.Equal(-1, Assert.Single(await primary.CookiesAsync(), cookie => cookie.Name == IdentityCookie).Expires);
            await using var second = await browser.NewContextAsync(new() { BaseURL = origin });
            var secondPage = await second.NewPageAsync();
            await LoginAsync(secondPage, merchant.Email!);
            var currentCard = secondPage.Locator("article").Filter(new() { HasText = "Current session" });
            var secondId = await currentCard.Locator("input[name=id]").GetAttributeAsync("value");
            Assert.NotNull(secondId);

            await using var outsider = await browser.NewContextAsync(new() { BaseURL = origin });
            var outsidePage = await outsider.NewPageAsync();
            await LoginAsync(outsidePage, other.Email!);
            Assert.Equal(400, (await outsider.APIRequest.PostAsync("/Account/Sessions?handler=Revoke")).Status);
            var outsideForm = outsidePage.Locator("form").Filter(new() { Has = outsidePage.Locator("input[name=id]") });
            await outsideForm.Locator("input[name=id]").EvaluateAsync("(field, id) => field.value = id", secondId);
            await outsideForm.GetByRole(AriaRole.Button, new() { Name = "Revoke session" }).ClickAsync();
            await secondPage.ReloadAsync();
            await Expect(secondPage.GetByRole(AriaRole.Heading, new() { Name = "Your sessions" })).ToBeVisibleAsync();

            await page.ReloadAsync();
            var otherSessionForm = page.Locator("form").Filter(new() { Has = page.Locator($"input[value='{secondId}']") });
            await otherSessionForm.GetByRole(AriaRole.Button, new() { Name = "Revoke session" }).ClickAsync();
            await ExpectSignedOutAsync(secondPage);
            await page.GetByRole(AriaRole.Button, new() { Name = "Revoke all sessions" }).ClickAsync();
            await ExpectSignedOutAsync(page);
            await outsidePage.ReloadAsync();
            await Expect(outsidePage.GetByRole(AriaRole.Heading, new() { Name = "Your sessions" })).ToBeVisibleAsync();

            await LoginAsync(page, merchant.Email!);
            await db.Users.Where(user => user.Id == merchant.Id).ExecuteUpdateAsync(
                update => update.SetProperty(user => user.IsActive, false), cancellation);
            await ExpectSignedOutAsync(page);

            var rejected = page.GetByText("Could not sign in with these details.");
            foreach (var address in new[] { pending.Email!, stopped.Email!, "missing@example.invalid", staff.Email! })
            {
                await LoginAsync(page, address);
                await Expect(rejected).ToBeVisibleAsync();
            }
            await LoginAsync(page, other.Email!, "/Admin/Login");
            await Expect(rejected).ToBeVisibleAsync();
            await LoginAsync(page, staffWithoutMfa.Email!, "/Admin/Login");
            await Expect(rejected).ToBeVisibleAsync();

            await page.GotoAsync("/Admin");
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Staff sign-in" })).ToBeVisibleAsync();
            await Expect(page.Locator("#Input_Remember")).ToHaveCountAsync(0);
            const string recoveredPassword = "a recovered disposable staff passphrase";
            await page.GotoAsync("/Account/Password/forgot?culture=en");
            await page.Locator("#Email").FillAsync(staff.Email!);
            await page.GetByRole(AriaRole.Button, new() { Name = "Send recovery link" }).ClickAsync();
            var mailbox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rawnaq", "VerificationMail");
            string? staffLink = null;
            for (var attempt = 0; attempt < 50 && staffLink is null; attempt++)
            {
                foreach (var file in Directory.Exists(mailbox) ? Directory.GetFiles(mailbox, "*.txt") : [])
                {
                    var lines = await File.ReadAllLinesAsync(file, cancellation);
                    if (lines.Length >= 4 && lines[0] == staff.Email && lines[1] == "Reset your Rawnaq password")
                    {
                        staffLink = lines[3];
                        File.Delete(file);
                        break;
                    }
                }
                if (staffLink is null)
                    await Task.Delay(100, cancellation);
            }
            Assert.NotNull(staffLink);
            var stage = await page.RunAndWaitForResponseAsync(
                () => page.EvaluateAsync("url => { window.location.assign(url); }", staffLink),
                response => response.Request.Method == "POST" &&
                    new Uri(response.Url).AbsolutePath.EndsWith("/Password/reset", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(302, stage.Status);
            await page.WaitForURLAsync("**/Account/Password/reset?culture=en&flow=*");
            await page.Locator("#new-password").FillAsync(recoveredPassword);
            await page.Locator("#confirm-password").FillAsync(recoveredPassword);
            await page.GetByRole(AriaRole.Button, new() { Name = "Save password" }).ClickAsync();
            await Expect(page.GetByText("Your password has been updated.")).ToBeVisibleAsync();
            Assert.DoesNotContain(await primary.CookiesAsync(), cookie => cookie.Name == IdentityCookie);
            await LoginAsync(page, staff.Email!, "/Admin/Login");
            await Expect(rejected).ToBeVisibleAsync();
            await LoginAsync(page, staff.Email!, "/Admin/Login", recoveredPassword);
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Verify your sign-in" })).ToBeVisibleAsync();
            Assert.DoesNotContain(await primary.CookiesAsync(), cookie => cookie.Name == IdentityCookie);
            var challengeCookie = Assert.Single(await primary.CookiesAsync(), cookie => cookie.Name == "__Host-Rawnaq.Mfa");
            Assert.True(challengeCookie.Secure && challengeCookie.HttpOnly && challengeCookie.SameSite == SameSiteAttribute.Strict);
            await CaptureAsync(page, screenshots, "staff-challenge-en");
            Assert.Equal(400, (await primary.APIRequest.PostAsync("/Admin/Challenge")).Status);
            await page.GotoAsync("/Admin");
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Staff sign-in" })).ToBeVisibleAsync();
            await page.GotoAsync("/Admin/Challenge?culture=ar");
            await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
            await CaptureAsync(page, screenshots, "staff-challenge-ar");
            await page.GetByRole(AriaRole.Link, new() { Name = "English" }).ClickAsync();
            await page.Locator("#Code").FillAsync(AuthenticatorCode(staffKey!));
            await page.GetByRole(AriaRole.Button, new() { Name = "Verify code" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Administration" })).ToBeVisibleAsync();
            Assert.DoesNotContain(await primary.CookiesAsync(), cookie => cookie.Name == "__Host-Rawnaq.Mfa");
            Assert.Equal(-1, Assert.Single(await primary.CookiesAsync(), cookie => cookie.Name == IdentityCookie).Expires);
            clock.Advance(TimeSpan.FromMinutes(29));
            await page.ReloadAsync();
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Administration" })).ToBeVisibleAsync();
            clock.Advance(TimeSpan.FromMinutes(30));
            await page.ReloadAsync();
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Staff sign-in" })).ToBeVisibleAsync();

            clock.Advance(TimeSpan.FromHours(8));
            await ExpectSignedOutAsync(outsidePage);
            // Exercise lockout and the request limiter in a separate host below, with a fresh rate window.
            await VerifyFailureLimitsAsync(runtime.ConnectionString, locked, clock, cancellation);
        }
        finally
        {
            var userIds = fixtures.Select(user => user.Id).ToArray();
            var accountIds = fixtureAccounts.ToArray();
            await db.Users.Where(user => userIds.Contains(user.Id)).ExecuteDeleteAsync(cancellation);
            await db.Accounts.Where(account => accountIds.Contains(account.Id)).ExecuteDeleteAsync(cancellation);
        }
    }

    private static async Task VerifyFailureLimitsAsync(string connection, RawnaqUser locked, TimeProvider clock,
        CancellationToken cancellation)
    {
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = connection }));
            host.ConfigureServices(services => services.AddSingleton(clock));
        });
        using var client = app.CreateClient();
        const string path = "/Account/Login?culture=en";
        var html = await client.GetStringAsync(path, cancellation);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);

        async Task<HttpResponseMessage> AttemptAsync(string address, string password)
        {
            using var fields = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Input.Email"] = address, ["Input.Password"] = password, ["__RequestVerificationToken"] = token
            });
            return await client.PostAsync(path, fields, cancellation);
        }

        var start = DateTimeOffset.UtcNow;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var response = await AttemptAsync(locked.Email!, "wrong disposable password");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Could not sign in with these details.", await response.Content.ReadAsStringAsync(cancellation));
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
        var lockoutEnd = await db.Users.Where(user => user.Id == locked.Id).Select(user => user.LockoutEnd).SingleAsync(cancellation);
        Assert.NotNull(lockoutEnd);
        Assert.InRange(lockoutEnd.Value, start.AddMinutes(14.9), DateTimeOffset.UtcNow.AddMinutes(15.1));
        using (var response = await AttemptAsync(locked.Email!, Password))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Could not sign in with these details.", await response.Content.ReadAsStringAsync(cancellation));
        }

        for (var attempt = 6; attempt < 20; attempt++)
        {
            using var response = await AttemptAsync("limit@example.invalid", Password);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var limited = await AttemptAsync("limit@example.invalid", Password);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    private static async Task VerifyLoginUiAsync(IPage page, string? screenshots)
    {
        foreach (var (device, width, height) in new[] { ("mobile", 390, 844), ("tablet", 768, 1024), ("desktop", 1440, 1000) })
        {
            await page.SetViewportSizeAsync(width, height);
            foreach (var (culture, direction, apply) in new[] { ("en", "ltr", "Apply appearance"), ("ar", "rtl", "تطبيق المظهر") })
            {
                foreach (var theme in new[] { "light", "dark" })
                {
                    await page.GotoAsync($"/Account/Login?culture={culture}");
                    await page.Locator("#theme").SelectOptionAsync(theme);
                    await page.GetByRole(AriaRole.Button, new() { Name = apply }).ClickAsync();
                    foreach (var (area, route) in new[] { ("merchant", "Account"), ("staff", "Admin") })
                    {
                        await page.GotoAsync($"/{route}/Login?culture={culture}");
                        await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", direction);
                        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", theme);
                        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
                        await CaptureAsync(page, screenshots, $"{area}-login-{culture}-{theme}-{device}");
                    }
                }
            }
        }

        foreach (var (culture, email, password) in new[]
        {
            ("en", "Enter your email address.", "Enter a password."),
            ("ar", "أدخل بريدك الإلكتروني.", "أدخل كلمة مرور.")
        })
        {
            await page.GotoAsync($"/Account/Login?culture={culture}");
            var form = page.Locator("main form");
            Assert.False(await form.EvaluateAsync<bool>("form => form.checkValidity()"));
            await form.EvaluateAsync("form => { form.noValidate = true; form.requestSubmit(); }");
            await Expect(page.Locator("#login-email-error")).ToHaveTextAsync(email);
            await Expect(page.Locator("#login-password-error")).ToHaveTextAsync(password);
        }

        await page.Locator("#theme").SelectOptionAsync("system");
        await page.GetByRole(AriaRole.Button, new() { Name = "تطبيق المظهر" }).ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "system");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        Assert.True(await page.EvaluateAsync<bool>("matchMedia('(prefers-color-scheme: dark)').matches"));
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        Assert.False(await page.EvaluateAsync<bool>("matchMedia('(prefers-color-scheme: dark)').matches"));
    }

    private static async Task CaptureAsync(IPage page, string? directory, string filename)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return;
        Directory.CreateDirectory(directory);
        await page.EvaluateAsync("document.fonts.ready.then(() => true)");
        await page.ScreenshotAsync(new()
        {
            Path = Path.Combine(directory, filename + ".png"), FullPage = true, Animations = ScreenshotAnimations.Disabled
        });
    }

    internal static string AuthenticatorCode(string secret) => AuthenticatorCode(secret, 0);

    internal static string AuthenticatorCode(string secret, int stepOffset)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var key = new List<byte>();
        var bits = 0;
        var value = 0;
        foreach (var character in secret)
        {
            value = (value << 5) | alphabet.IndexOf(character);
            bits += 5;
            if (bits < 8)
                continue;
            bits -= 8;
            key.Add((byte)(value >> bits));
        }

        Span<byte> step = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(step, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30 + stepOffset);
        var hashed = HMACSHA1.HashData(key.ToArray(), step);
        var offset = hashed[^1] & 15;
        var code = (BinaryPrimitives.ReadInt32BigEndian(hashed.AsSpan(offset, 4)) & int.MaxValue) % 1_000_000;
        return code.ToString("D6", CultureInfo.InvariantCulture);
    }

    internal static string NextAuthenticatorCode(string secret, HashSet<string> used)
    {
        for (var offset = -1; offset <= 2; offset++)
        {
            var code = AuthenticatorCode(secret, offset);
            if (used.Add(code))
                return code;
        }
        throw new InvalidOperationException("All current test time steps have already been used.");
    }

    private sealed class SessionClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan duration) => now += duration;
    }
}
