using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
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

        await using (var database = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(migration.ConnectionString).Options))
            await database.Database.MigrateAsync(cancellation);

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
        long? accountId = null;
        try
        {
            var accountsBefore = await db.Accounts.CountAsync(cancellation);
            await SubmitRegistration(address);
            var merchant = await db.Users.AsNoTracking().SingleAsync(user => user.Email == address, cancellation);
            accountId = merchant.AccountId;
            Assert.NotNull(accountId);
            Assert.Equal(UserKind.Merchant, merchant.Kind);
            Assert.False(merchant.EmailConfirmed);
            Assert.Equal(accountsBefore + 1, await db.Accounts.CountAsync(cancellation));
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM RegistrationConsents WHERE UserId = {merchant.Id}").SingleAsync(cancellation));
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

            await page.Locator("#theme").SelectOptionAsync("dark");
            await page.GetByRole(AriaRole.Button, new() { Name = "Apply appearance" }).ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
            await page.GetByRole(AriaRole.Link, new() { Name = "العربية" }).ClickAsync();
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
        }
        finally
        {
            if (messageFile is not null)
                File.Delete(messageFile);
            if (accountId is { } id)
            {
                await db.Users.Where(user => user.AccountId == id && user.Email == address).ExecuteDeleteAsync(cancellation);
                await db.Accounts.Where(account => account.Id == id &&
                    !db.Users.Any(user => user.AccountId == id)).ExecuteDeleteAsync(cancellation);
            }
        }
    }
}
