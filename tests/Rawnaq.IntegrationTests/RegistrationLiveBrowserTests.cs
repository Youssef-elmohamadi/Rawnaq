using System.Net;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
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
public sealed class RegistrationLiveBrowserTests
{
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact(Skip = "Separate migration and runtime credentials for rawnaq_identity_test are required.",
        SkipUnless = nameof(HasIsolatedConnections))]
    public async Task MerchantRegistersAndConfirmsThroughRealLocalMailbox()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        Assert.NotEqual(runtime.UserID, migration.UserID);

        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed.");

        await using (var database = new RawnaqDbContext(TestDatabase.Options(migration.ConnectionString)))
        {
            var prior = database.Database.GetMigrations().Single(name => name.EndsWith("_ServerAccountSessions", StringComparison.Ordinal));
            var recoveryMigration = database.Database.GetMigrations().Single(name => name.EndsWith("_PasswordRecovery", StringComparison.Ordinal));
            var migrator = database.GetService<IMigrator>();
            await migrator.MigrateAsync(recoveryMigration, cancellation);
            await migrator.MigrateAsync(prior, cancellation);
            Assert.DoesNotContain(recoveryMigration, await database.Database.GetAppliedMigrationsAsync(cancellation));
            await migrator.MigrateAsync(recoveryMigration, cancellation);
            Assert.Contains(recoveryMigration, await database.Database.GetAppliedMigrationsAsync(cancellation));
            await migrator.MigrateAsync(cancellationToken: cancellation);
        }

        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString,
                    ["Registration:PublicOrigin"] = ""
                }));
        });
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = string.IsNullOrWhiteSpace(channel) ? "chromium" : channel
        });
        await using var context = await browser.NewContextAsync(new() { BaseURL = client.BaseAddress!.AbsoluteUri });
        var page = await context.NewPageAsync();
        var address = $"rawnaq-e2e-{Guid.NewGuid():N}@example.invalid";
        var mailbox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rawnaq", "VerificationMail");
        var before = Directory.Exists(mailbox) ? Directory.GetFiles(mailbox, "*.txt").ToHashSet() : [];

        async Task SubmitRegistration(string email)
        {
            await page.GotoAsync("/Account/Register?culture=en");
            await page.Locator("#Input_Name").FillAsync("Browser test merchant");
            await page.Locator("#Input_Email").FillAsync(email);
            await page.Locator("#registration-password").FillAsync("a synthetic long passphrase");
            await page.Locator("#registration-confirmation").FillAsync("a synthetic long passphrase");
            await page.Locator("#Input_AcceptTerms").CheckAsync();
            await page.Locator("#Input_AcceptPrivacy").CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Create account" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Check your email" })).ToBeVisibleAsync();
        }

        string? messageFile = null;
        string? recoveryFile = null;
        string? notificationFile = null;
        long? accountId = null;
        try
        {
            var accountsBefore = await db.Accounts.CountAsync(cancellation);
            await SubmitRegistration(address);
            var merchant = await db.Users.AsNoTracking().SingleAsync(user => user.Email == address, cancellation);
            accountId = await db.Database.SqlQuery<long>(
                $"SELECT AccountId AS Value FROM MerchantMemberships WHERE UserId={merchant.Id} AND Role=1").SingleAsync(cancellation);
            Assert.NotNull(accountId);
            Assert.Equal(UserKind.Merchant, merchant.Kind);
            Assert.False(merchant.EmailConfirmed);
            Assert.Equal(accountsBefore + 1, await db.Accounts.CountAsync(cancellation));
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM RegistrationConsents WHERE UserId = {merchant.Id}").SingleAsync(cancellation));
            using var deliveryTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deliveryTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            while (!await db.VerificationOutbox.AsNoTracking().AnyAsync(row => row.UserId == merchant.Id && row.SentAtUtc != null, deliveryTimeout.Token))
                await Task.Delay(100, deliveryTimeout.Token);
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM VerificationOutbox WHERE UserId = {merchant.Id} AND SentAtUtc IS NOT NULL")
                .SingleAsync(cancellation));
            Assert.DoesNotContain(await context.CookiesAsync(), cookie => cookie.Name == "__Host-Rawnaq.Identity");

            var newMessages = Directory.GetFiles(mailbox, "*.txt").Where(file => !before.Contains(file));
            messageFile = Assert.Single(newMessages, file => File.ReadLines(file).FirstOrDefault() == address);
            var link = new Uri((await File.ReadAllLinesAsync(messageFile, cancellation))[^1]);
            Assert.True(link.IsLoopback && link.AbsolutePath == "/Account/Confirm" && link.Fragment.Length > 1);
            // Keep the real token out of Playwright's navigation call log.
            await page.EvaluateAsync("url => { window.location.assign(url); }", link.AbsoluteUri);
            await page.WaitForURLAsync("**/Account/Confirm?culture=en&flow=*");
            Assert.False(page.Url.Contains(link.Fragment[1..], StringComparison.Ordinal));
            var pending = Assert.Single(await context.CookiesAsync(), cookie => cookie.Name == "Rawnaq.EmailConfirmation");
            Assert.True(pending.HttpOnly && pending.Secure && pending.SameSite == SameSiteAttribute.Strict);
            Assert.Equal("/Account/Confirm", pending.Path);
            await Expect(page.Locator("input[name=token]")).ToHaveCountAsync(0);

            await page.Locator("[data-theme-choice=dark]").ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
            await page.GetByRole(AriaRole.Link, new() { Name = "العربية", Exact = true }).ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
            await page.GetByRole(AriaRole.Button, new() { Name = "تأكيد البريد" }).ClickAsync();
            await Expect(page.GetByText("تم تأكيد بريدك الإلكتروني.")).ToBeVisibleAsync();
            Assert.True(await db.Users.Where(user => user.Id == merchant.Id)
                .Select(user => user.EmailConfirmed).SingleAsync(cancellation));
            Assert.DoesNotContain(await context.CookiesAsync(), cookie =>
                cookie.Name is "__Host-Rawnaq.Identity" or "Rawnaq.EmailConfirmation");

            await SubmitRegistration(address.ToUpperInvariant());
            Assert.Equal(accountsBefore + 1, await db.Accounts.CountAsync(cancellation));
            Assert.Equal(1, await db.Users.CountAsync(user => user.NormalizedEmail == address.ToUpperInvariant(), cancellation));
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM VerificationOutbox WHERE UserId = {merchant.Id}").SingleAsync(cancellation));
            Assert.DoesNotContain(await context.CookiesAsync(), cookie => cookie.Name == "__Host-Rawnaq.Identity");

            // Phase 2.2 must leave credits and trial grants absent from the persisted model.
            Assert.DoesNotContain(db.Model.GetEntityTypes(), entity =>
                new[] { "Credit", "Wallet", "Ledger", "Trial" }.Any(term =>
                    entity.ClrType.Name.Contains(term, StringComparison.OrdinalIgnoreCase)));

            var screenshots = Environment.GetEnvironmentVariable("RAWNAQ_RECOVERY_SCREENSHOTS");
            await VerifyRecoveryLayoutAsync(page, "/Account/Password/forgot?culture=en", "forgot", screenshots);
            await page.SetViewportSizeAsync(390, 844);
            await page.GotoAsync("/Account/Password/forgot?culture=ar");
            await page.Locator("main form").EvaluateAsync("form => { form.noValidate = true; form.requestSubmit(); }");
            await Expect(page.Locator("#recovery-email-error")).ToHaveTextAsync("أدخل بريدك الإلكتروني.");
            await page.GotoAsync("/Account/Password/forgot?culture=en");
            await page.Locator("main form").EvaluateAsync("form => { form.noValidate = true; form.requestSubmit(); }");
            await Expect(page.Locator("#recovery-email-error")).ToHaveTextAsync("Enter your email address.");
            if (!string.IsNullOrWhiteSpace(screenshots))
            {
                Directory.CreateDirectory(screenshots);
                await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, "forgot-en-mobile.png"), FullPage = true });
            }
            await page.SetViewportSizeAsync(1024, 768);
            await page.Locator("#Email").FillAsync(address);
            await page.GetByRole(AriaRole.Button, new() { Name = "Send recovery link" }).ClickAsync();
            await Expect(page.GetByText("If the account is eligible, a recovery link will be sent.")).ToBeVisibleAsync();
            recoveryFile = await WaitForRecoveryAsync();
            var recoveryLink = (await File.ReadAllLinesAsync(recoveryFile, cancellation))[^1];
            await page.EvaluateAsync("url => { window.location.assign(url); }", recoveryLink);
            await page.WaitForURLAsync("**/Account/Password/reset?culture=en&flow=*");
            var safeUrl = page.Url;
            await VerifyRecoveryLayoutAsync(page, safeUrl, "reset", screenshots);
            await page.GotoAsync(safeUrl);
            await page.Locator("[data-theme-choice=dark]").ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
            await page.GetByRole(AriaRole.Link, new() { Name = "العربية", Exact = true }).ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
            if (!string.IsNullOrWhiteSpace(screenshots))
            {
                Directory.CreateDirectory(screenshots);
                await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, "reset-ar-dark.png"), FullPage = true });
            }
            await page.GotoAsync(safeUrl);
            await page.Locator("#new-password").FillAsync("a different disposable passphrase");
            await page.Locator("#confirm-password").FillAsync("a different disposable passphrase");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save password" }).ClickAsync();
            await Expect(page.GetByText("Your password has been updated.")).ToBeVisibleAsync();
            Assert.DoesNotContain(await context.CookiesAsync(), cookie => cookie.Name == "__Host-Rawnaq.Identity");
            notificationFile = Assert.Single(Directory.GetFiles(mailbox, "*.txt").Where(file =>
                !before.Contains(file) && file != messageFile && file != recoveryFile),
                file => File.ReadLines(file).FirstOrDefault() == address);
            await page.EvaluateAsync("url => { window.location.assign(url); }", recoveryLink);
            await page.WaitForURLAsync("**/Account/Password/reset?culture=en&flow=*");
            await page.Locator("#new-password").FillAsync("another disposable passphrase");
            await page.Locator("#confirm-password").FillAsync("another disposable passphrase");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save password" }).ClickAsync();
            await Expect(page.GetByText("This recovery link is invalid or has expired.")).ToBeVisibleAsync();

            await page.GotoAsync("/Account/Login?culture=en");
            await page.Locator("#Input_Email").FillAsync(address);
            await page.Locator("#login-password").FillAsync("a different disposable passphrase");
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Your sessions" })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Change password" }).ClickAsync();
            await VerifyRecoveryLayoutAsync(page, new Uri(page.Url).PathAndQuery, "change", screenshots);
            await page.GotoAsync("/Account/Password/change?culture=en");
            Assert.Equal(400, (await context.APIRequest.PostAsync("/Account/Password/change")).Status);
            if (!string.IsNullOrWhiteSpace(screenshots))
                await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, "change-en.png"), FullPage = true });
            await page.Locator("#current-password").FillAsync("a different disposable passphrase");
            await page.Locator("#new-password").FillAsync("a freshly changed disposable passphrase");
            await page.Locator("#confirm-password").FillAsync("a freshly changed disposable passphrase");
            await page.GetByRole(AriaRole.Button, new() { Name = "Save password" }).ClickAsync();
            await Expect(page.GetByText("Your password has been updated.")).ToBeVisibleAsync();
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM AccountSessions WHERE UserId = {merchant.Id} AND RevokedAtUtc IS NULL").SingleAsync(cancellation));

            async Task<string> RequestFreshTokenAsync()
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE PasswordRecoveryRequests SET RequestedAtUtc = RequestedAtUtc - INTERVAL 2 MINUTE WHERE UserId = {merchant.Id}",
                    cancellation);
                var files = Directory.GetFiles(mailbox, "*.txt").ToHashSet();
                await using var requestScope = app.Services.CreateAsyncScope();
                await requestScope.ServiceProvider.GetRequiredService<IPasswordRecovery>().RequestAsync(address,
                    new Uri(client.BaseAddress!, "/Account/Password/reset"), cancellation);
                var file = Assert.Single(Directory.GetFiles(mailbox, "*.txt"), path =>
                    !files.Contains(path) && File.ReadLines(path).FirstOrDefault() == address);
                return new Uri((await File.ReadAllLinesAsync(file, cancellation))[^1]).Fragment[1..];
            }

            async Task<PasswordOutcome> ResetAsync(string token)
            {
                await using var resetScope = app.Services.CreateAsyncScope();
                return await resetScope.ServiceProvider.GetRequiredService<IPasswordRecovery>()
                    .ResetAsync(token, "a disposable concurrent passphrase", cancellation);
            }

            var superseded = await RequestFreshTokenAsync();
            var expired = await RequestFreshTokenAsync();
            Assert.Equal(PasswordOutcome.InvalidLink, await ResetAsync(superseded));
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE PasswordRecoveryRequests SET ExpiresAtUtc = UTC_TIMESTAMP(6) - INTERVAL 1 MINUTE WHERE UserId = {merchant.Id} AND ClosedAtUtc IS NULL",
                cancellation);
            Assert.Equal(PasswordOutcome.InvalidLink, await ResetAsync(expired));
            var concurrent = await RequestFreshTokenAsync();
            var changedFirstCharacter = concurrent[0] == 'A' ? 'B' : 'A';
            Assert.Equal(PasswordOutcome.InvalidLink, await ResetAsync(changedFirstCharacter + concurrent[1..]));
            using var failingMailApp = app.WithWebHostBuilder(host =>
                host.ConfigureServices(services => services.AddSingleton<IEmailService, FailingMail>()));
            async Task<PasswordOutcome> ResetWithMailFailureAsync()
            {
                await using var resetScope = failingMailApp.Services.CreateAsyncScope();
                return await resetScope.ServiceProvider.GetRequiredService<IPasswordRecovery>()
                    .ResetAsync(concurrent, "a disposable concurrent passphrase", cancellation);
            }
            var outcomes = await Task.WhenAll(ResetWithMailFailureAsync(), ResetWithMailFailureAsync());
            Assert.Contains(PasswordOutcome.Changed, outcomes);
            Assert.Contains(PasswordOutcome.InvalidLink, outcomes);
            Assert.Equal(0, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM AccountSessions WHERE UserId = {merchant.Id} AND RevokedAtUtc IS NULL").SingleAsync(cancellation));

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE PasswordRecoveryRequests SET RequestedAtUtc = RequestedAtUtc - INTERVAL 2 MINUTE WHERE UserId = {merchant.Id}",
                cancellation);
            var queue = Path.Combine(Path.GetTempPath(), $"rawnaq-recovery-{Guid.NewGuid():N}");
            var failed = new RecordingRecoveryMail(false);
            var resumed = new RecordingRecoveryMail(true);
            WebApplicationFactory<Program> Dispatcher(RecordingRecoveryMail sender) =>
                app.WithWebHostBuilder(host =>
                {
                    host.ConfigureAppConfiguration((_, settings) => settings.AddInMemoryCollection(
                        new Dictionary<string, string?> { ["RecoveryQueue:TestDirectory"] = queue }));
                    host.ConfigureServices(services => services.AddSingleton<IEmailService>(sender));
                });

            using (var beforeRestart = Dispatcher(failed))
            {
                await using var dispatcherScope = beforeRestart.Services.CreateAsyncScope();
                await dispatcherScope.ServiceProvider.GetRequiredService<IRecoverySubmission>().SubmitAsync(address,
                    new Uri(client.BaseAddress!, "/Account/Password/reset"), cancellation);
                await failed.Attempt.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellation);
                Assert.Single(Directory.GetFiles(queue, "*.job"));
                using var timingClient = beforeRestart.CreateClient();
                const string requestPage = "/Account/Password/forgot?culture=en";
                var requestHtml = await timingClient.GetStringAsync(requestPage, cancellation);
                var antiforgery = Regex.Match(requestHtml, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
                Assert.NotEmpty(antiforgery);
                async Task<double> SubmitAndMeasureAsync(string email)
                {
                    using var fields = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["Email"] = email, ["__RequestVerificationToken"] = antiforgery
                    });
                    var start = Stopwatch.GetTimestamp();
                    using var response = await timingClient.PostAsync(requestPage, fields, cancellation);
                    var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Contains("If the account is eligible, a recovery link will be sent.",
                        await response.Content.ReadAsStringAsync(cancellation));
                    return elapsed;
                }

                var unknown = "x" + address[1..];
                await SubmitAndMeasureAsync(unknown);
                var knownSamples = new List<double>();
                var unknownSamples = new List<double>();
                for (var sample = 0; sample < 5; sample++)
                {
                    knownSamples.Add(await SubmitAndMeasureAsync(address));
                    unknownSamples.Add(await SubmitAndMeasureAsync(unknown));
                }
                Assert.InRange(Math.Abs(knownSamples.Order().ElementAt(2) - unknownSamples.Order().ElementAt(2)), 0, 300);
            }
            using (var afterRestart = Dispatcher(resumed))
            {
                _ = afterRestart.Services;
                await resumed.Attempt.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellation);
                Assert.True(await failed.Attempt.Task == await resumed.Attempt.Task, "Restart must retry the original link.");
            }
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM PasswordRecoveryRequests WHERE UserId = {merchant.Id} AND ClosedAtUtc IS NULL")
                .SingleAsync(cancellation));

            async Task<string> WaitForRecoveryAsync()
            {
                for (var attempt = 0; attempt < 50; attempt++)
                {
                    foreach (var file in Directory.GetFiles(mailbox, "*.txt"))
                    {
                        if (before.Contains(file) || file == messageFile)
                            continue;
                        var lines = await File.ReadAllLinesAsync(file, cancellation);
                        if (lines.Length >= 4 && lines[0] == address && lines[1] == "Reset your Rawnaq password")
                            return file;
                    }
                    await Task.Delay(100, cancellation);
                }
                throw new TimeoutException("The local recovery dispatcher did not deliver a message.");
            }
        }
        finally
        {
            if (messageFile is not null)
                File.Delete(messageFile);
            if (recoveryFile is not null)
                File.Delete(recoveryFile);
            if (notificationFile is not null)
                File.Delete(notificationFile);
            if (Directory.Exists(mailbox))
            {
                foreach (var file in Directory.GetFiles(mailbox, "*.txt")
                    .Where(file => !before.Contains(file) && File.ReadLines(file).FirstOrDefault() == address))
                    File.Delete(file);
            }
            if (accountId is { } id)
            {
                await db.Users.Where(user => user.Email == address).ExecuteDeleteAsync(cancellation);
                await db.Accounts.Where(account => account.Id == id).ExecuteDeleteAsync(cancellation);
            }
        }
    }

    private static async Task VerifyRecoveryLayoutAsync(IPage page, string route, string name, string? screenshots)
    {
        foreach (var (device, width, height) in new[] { ("mobile", 390, 844), ("tablet", 768, 1024), ("desktop", 1440, 1000) })
        {
            await page.SetViewportSizeAsync(width, height);
            foreach (var (locale, direction) in new[] { ("en", "ltr"), ("ar", "rtl") })
            {
                var destination = route.Replace("culture=ar", $"culture={locale}", StringComparison.Ordinal)
                    .Replace("culture=en", $"culture={locale}", StringComparison.Ordinal);
                foreach (var theme in new[] { "light", "dark", "system" })
                {
                    await page.GotoAsync(destination);
                    await page.Locator($"[data-theme-choice={theme}]").ClickAsync();
                    await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", direction);
                    await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", theme);
                    if (theme == "system")
                    {
                        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
                        Assert.True(await page.EvaluateAsync<bool>("matchMedia('(prefers-color-scheme: dark)').matches"));
                        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
                        Assert.True(await page.EvaluateAsync<bool>("matchMedia('(prefers-color-scheme: light)').matches"));
                    }
                    Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
                    if (!string.IsNullOrWhiteSpace(screenshots) && theme != "system")
                    {
                        Directory.CreateDirectory(screenshots);
                        await page.EvaluateAsync("document.fonts.ready.then(() => true)");
                        await page.ScreenshotAsync(new()
                        {
                            Path = Path.Combine(screenshots, $"{name}-{locale}-{theme}-{device}.png"),
                            FullPage = true, Animations = ScreenshotAnimations.Disabled
                        });
                    }
                }

                if (device != "desktop")
                    continue;

                var fields = name switch
                {
                    "forgot" => new[] { "#recovery-email-error" },
                    "reset" => new[] { "#new-password-error", "#confirm-password-error" },
                    _ => new[] { "#current-password-error", "#new-password-error", "#confirm-password-error" }
                };
                var form = page.Locator("main form[data-single-submit]");
                Assert.False(await form.EvaluateAsync<bool>("form => form.checkValidity()"));
                await form.EvaluateAsync("form => { form.noValidate = true; form.requestSubmit(); }");
                foreach (var field in fields)
                {
                    var expected = (field, locale) switch
                    {
                        ("#recovery-email-error", "ar") => "أدخل بريدك الإلكتروني.",
                        ("#recovery-email-error", _) => "Enter your email address.",
                        ("#new-password-error", "ar") => "أدخل من 12 إلى 256 حرفًا.",
                        ("#new-password-error", _) => "Enter 12 to 256 characters.",
                        ("#current-password-error", "ar") => "أدخل كلمة المرور الحالية.",
                        ("#current-password-error", _) => "Enter the current password.",
                        (_, "ar") => "يجب أن تتطابق كلمتا المرور.",
                        _ => "The passwords must match."
                    };
                    await Expect(page.Locator(field)).ToHaveTextAsync(expected);
                }
            }
        }
    }

    private sealed class FailingMail : IEmailService
    {
        public bool IsAvailable => true;
        public Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken) =>
            throw new IOException("Synthetic mailbox failure");
    }

    private sealed class RecordingRecoveryMail(bool succeeds) : IEmailService
    {
        public bool IsAvailable => true;
        public TaskCompletionSource<Uri?> Attempt { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken)
        {
            Attempt.TrySetResult(message.ConfirmationLink);
            return Task.FromResult(succeeds);
        }
    }
}
