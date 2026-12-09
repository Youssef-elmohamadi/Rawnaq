using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using MySql.Data.MySqlClient;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using static Microsoft.Playwright.Assertions;
using static Rawnaq.IntegrationTests.RegistrationDatabaseTests;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class MerchantTeamBrowserTests
{
    private const string Password = "disposable merchant team passphrase";
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact(Skip = "Dedicated isolated MySQL credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task InvitationDeliveryResumesAnInterruptedLeaseWithTheSameLink()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        Assert.NotEqual(runtime.UserID, migration.UserID);
        await using var db = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(migration.ConnectionString).Options);
        await db.Database.MigrateAsync(cancellation);
        var owner = new RawnaqUser { Kind = UserKind.Merchant, Email = $"team-delivery-{Guid.NewGuid():N}@example.invalid",
            NormalizedEmail = Guid.NewGuid().ToString("N"), EmailConfirmed = true };
        var account = new Account();
        db.AddRange(account, owner);
        await db.SaveChangesAsync(cancellation);
        var recipient = $"team-mail-{Guid.NewGuid():N}@example.invalid";
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
        var link = new Uri("https://localhost/Account/AcceptTeamInvitation#" + token);
        var keys = Directory.CreateTempSubdirectory("rawnaq-team-dispatch-");
        var protection = DataProtectionProvider.Create(keys);
        var payload = protection.CreateProtector("Rawnaq.MerchantInvitationDelivery.v1").Protect(link.AbsoluteUri);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                VALUES ({account.Id}, {owner.Id}, 1, 1, 0, 0, 1, UTC_TIMESTAMP(6));
                INSERT INTO MerchantInvitations (AccountId, IssuerId, Address, NormalizedAddress, Role, Digest, SentAtUtc, ExpiresAtUtc)
                VALUES ({account.Id}, {owner.Id}, {recipient}, {recipient.ToUpperInvariant()}, 5, {digest},
                    UTC_TIMESTAMP(6), DATE_ADD(UTC_TIMESTAMP(6), INTERVAL 48 HOUR));
                INSERT INTO MerchantInvitationDeliveries (InvitationId, Digest, ProtectedLink, Locale, AvailableAtUtc, Attempts)
                SELECT Id, Digest, {payload}, 'en', UTC_TIMESTAMP(6), 0 FROM MerchantInvitations WHERE AccountId={account.Id};
                """, cancellation);

            var failed = new InterruptedSender(waitForStop: false);
            using (var initial = Host(failed))
            {
                using var client = initial.CreateClient();
                Assert.True(await failed.Link.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellation) == link);
                await WaitUntilAsync(async () => await db.Database.SqlQuery<long>($"""
                    SELECT COUNT(*) AS Value FROM MerchantInvitationDeliveries job
                    JOIN MerchantInvitations invite ON invite.Id=job.InvitationId
                    WHERE invite.AccountId={account.Id} AND job.Attempts>=1 AND job.LeaseId IS NULL
                    """).SingleAsync(cancellation) == 1, cancellation);
            }
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE MerchantInvitationDeliveries job JOIN MerchantInvitations invite ON invite.Id=job.InvitationId
                SET job.AvailableAtUtc=UTC_TIMESTAMP(6) WHERE invite.AccountId={account.Id};
                """, cancellation);
            var interrupted = new InterruptedSender(waitForStop: true);
            using (var beforeRestart = Host(interrupted))
            {
                using var client = beforeRestart.CreateClient();
                Assert.True(await interrupted.Link.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellation) == link);
            }
            Assert.Equal(1, await db.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM MerchantInvitationDeliveries job
                JOIN MerchantInvitations invite ON invite.Id=job.InvitationId
                WHERE invite.AccountId={account.Id} AND job.LeaseId IS NOT NULL AND job.Attempts>=2
                """).SingleAsync(cancellation));
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE MerchantInvitationDeliveries job JOIN MerchantInvitations invite ON invite.Id=job.InvitationId
                SET job.LeaseUntilUtc=UTC_TIMESTAMP(6) WHERE invite.AccountId={account.Id};
                """, cancellation);
            using var restarted = Host(null);
            using var restartedClient = restarted.CreateClient();
            Assert.True(await ReadInvitationAsync(recipient, cancellation) == link.AbsoluteUri);
            await WaitUntilAsync(async () => await db.Database.SqlQuery<long>($"""
                SELECT COUNT(*) AS Value FROM MerchantInvitationDeliveries job
                JOIN MerchantInvitations invite ON invite.Id=job.InvitationId WHERE invite.AccountId={account.Id}
                """).SingleAsync(cancellation) == 0, cancellation);
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM MerchantInvitations WHERE AccountId={account.Id} AND Digest={digest}")
                .SingleAsync(cancellation));
        }
        finally
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM MerchantInvitations WHERE AccountId={account.Id}", cancellation);
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM MerchantMemberships WHERE AccountId={account.Id}", cancellation);
            await db.Users.Where(item => item.Id == owner.Id).ExecuteDeleteAsync(cancellation);
            await db.Accounts.Where(item => item.Id == account.Id).ExecuteDeleteAsync(cancellation);
            keys.Delete(recursive: true);
        }

        WebApplicationFactory<Program> Host(IEmailService? sender) => new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString }));
            host.ConfigureServices(services =>
            {
                services.AddSingleton<IDataProtectionProvider>(protection);
                if (sender is not null)
                    services.AddSingleton(sender);
            });
        });
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (await condition())
                return;
            await Task.Delay(300, cancellationToken);
        }
        throw new InvalidOperationException("The persisted delivery did not reach the expected state.");
    }

    private sealed class InterruptedSender(bool waitForStop) : IEmailService
    {
        public bool IsAvailable => true;
        public TaskCompletionSource<Uri?> Link { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken)
        {
            Link.TrySetResult(message.ConfirmationLink);
            if (waitForStop)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return false;
        }
    }

    [Fact(Skip = "Dedicated isolated MySQL credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task OwnerBackfillAndInvitationKeepBrowserTabsAndMembershipsIsolated()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runtime = ReadConnection(RuntimeVariable);
        var migration = ReadConnection(MigrationVariable);
        Assert.NotEqual(runtime.UserID, migration.UserID);
        // The rejected migration must close its physical connection and release MySQL's advisory lock.
        var nonPooled = new MySqlConnectionStringBuilder(migration.ConnectionString) { Pooling = false };
        await using var db = new RawnaqDbContext(new DbContextOptionsBuilder<RawnaqDbContext>()
            .UseMySQL(nonPooled.ConnectionString).Options);
        var latest = db.Database.GetMigrations().Single(item => item.EndsWith("_MerchantTeamMemberships", StringComparison.Ordinal));
        var before = db.Database.GetMigrations().Single(item => item.EndsWith("_RolesPermissionsAndAudit", StringComparison.Ordinal));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, cancellation);
        var orphan = await InsertLegacyAccountAsync();
        try
        {
            // Run the exact first SQL operation independently so a rejected preflight cannot retain EF's migration lock.
            var definition = new Rawnaq.Infrastructure.Persistence.Migrations.MerchantTeamMemberships();
            var preflight = Assert.IsType<SqlOperation>(definition.UpOperations.First());
            var rejection = await Assert.ThrowsAnyAsync<MySqlException>(() =>
                db.Database.ExecuteSqlRawAsync(preflight.Sql, cancellation));
            Assert.Contains("CK_Rawnaq_Unambiguous_Legacy_Owner", rejection.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(latest, await db.Database.GetAppliedMigrationsAsync(cancellation));
            Assert.Equal(0, await db.Database.SqlQueryRaw<long>(
                "SELECT COUNT(*) AS Value FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name='MerchantMemberships'")
                .SingleAsync(cancellation));
        }
        finally
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM Accounts WHERE Id = {orphan}", cancellation);
        }

        var (owner, first) = await LegacyMerchantAsync("First merchant");
        var (invited, second) = await LegacyMerchantAsync("Second merchant");
        try
        {
            await migrator.MigrateAsync(latest, cancellation);
            await AssertOwnersAsync();
            await migrator.MigrateAsync(before, cancellation);
            await migrator.MigrateAsync(latest, cancellation);
            await AssertOwnersAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc)
                VALUES ({first}, {invited.Id}, 3, 1, 0, 1, 1, UTC_TIMESTAMP(6))
                """, cancellation);
            await migrator.MigrateAsync(cancellationToken: cancellation);
            Assert.Equal(0, await db.Database.SqlQueryRaw<long>("""
                SELECT COUNT(*) AS Value FROM information_schema.columns
                WHERE table_schema=DATABASE() AND table_name='AspNetUsers' AND column_name='AccountId'
                """).SingleAsync(cancellation));
            await AssertOwnersAsync();
            Assert.Equal(2, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM MerchantMemberships WHERE UserId={invited.Id} AND IsActive=1").SingleAsync(cancellation));
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM MerchantMemberships WHERE UserId={invited.Id} AND AccountId={first} AND Role=3 AND Consume=1").SingleAsync(cancellation));
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM MerchantMemberships WHERE UserId={invited.Id} AND AccountId={first}", cancellation);
            await ExerciseBrowserAsync();
        }
        finally
        {
            if ((await db.Database.GetAppliedMigrationsAsync(cancellation)).Contains(latest))
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    DELETE FROM AspNetUsers WHERE Id IN (
                        SELECT m.UserId FROM MerchantMemberships m
                        WHERE m.AccountId IN ({first},{second}) AND m.UserId NOT IN ({owner.Id},{invited.Id})
                    )
                    """, cancellation);
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM MerchantTeamAudit WHERE AccountId IN ({first}, {second})", cancellation);
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM MerchantInvitations WHERE AccountId IN ({first}, {second})", cancellation);
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM MerchantMemberships WHERE AccountId IN ({first}, {second})", cancellation);
            }
            await db.Users.Where(user => user.Id == owner.Id || user.Id == invited.Id).ExecuteDeleteAsync(cancellation);
            await db.Accounts.Where(account => account.Id == first || account.Id == second).ExecuteDeleteAsync(cancellation);
        }

        async Task AssertOwnersAsync()
        {
            var count = await db.Database.SqlQuery<long>($"SELECT COUNT(*) AS Value FROM MerchantMemberships WHERE AccountId IN ({first}, {second}) AND Role = 1")
                .SingleAsync(cancellation);
            Assert.Equal(2, count);
        }

        async Task ExerciseBrowserAsync()
        {
            using var playwright = await Playwright.CreateAsync();
            var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath), "Chromium is required.");
            await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = channel });
            using var application = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            {
                host.UseEnvironment("Testing");
                host.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
                host.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString }));
            });
            application.UseKestrel(0);
            using var http = application.CreateClient();
            var url = http.BaseAddress!.AbsoluteUri;
            await using var ownerBrowser = await browser.NewContextAsync(new() { BaseURL = url });
            await using var memberBrowser = await browser.NewContextAsync(new() { BaseURL = url });
            var ownerPage = await ownerBrowser.NewPageAsync();
            var firstTab = await memberBrowser.NewPageAsync();
            var secondTab = await memberBrowser.NewPageAsync();
            await LoginAsync(ownerPage, owner.Email!);
            Assert.Equal(200, (await ownerPage.GotoAsync("/Account/Scopes?culture=ar"))!.Status);
            await Expect(ownerPage.Locator($".ui-workspace-grid a[href^='/Account/Team/{first}']")).ToBeVisibleAsync();
            await DesignReviewCapture.SaveAsync(ownerPage, "merchant-scopes-ar-light-desktop");
            await ownerPage.GotoAsync($"/Account/Team/{first}?culture=en");
            await DesignReviewCapture.SaveAsync(ownerPage, "merchant-team-en-light-desktop");
            Assert.Equal(403, (await ownerBrowser.APIRequest.GetAsync($"/Account/Team/{second}?tenantId={first}")).Status);
            Assert.Equal(403, await ownerPage.EvaluateAsync<int>("""
                async id => {
                    const form = document.querySelector("form:has(input[name=address])");
                    const payload = new URLSearchParams(new FormData(form));
                    payload.set('memberId', id);
                    payload.set('remove', 'true');
                    return (await fetch(form.action.replace('handler=Invite', 'handler=Member'), {
                        method: 'POST', body: payload
                    })).status;
                }
                """, owner.Id));
            await ownerPage.Locator("input[name=address]").FillAsync(invited.Email!);
            await ownerPage.Locator("form:has(input[name=address]) select[name=role]").SelectOptionAsync("Editor");
            await ownerPage.GetByRole(AriaRole.Button, new() { Name = "Send invitation" }).ClickAsync();
            await Expect(ownerPage.GetByText("The change was saved.")).ToBeVisibleAsync();
            var replacedLink = await ReadInvitationAsync(invited.Email!, cancellation);
            Assert.Equal(172800, await db.Database.SqlQuery<long>(
                $"SELECT TIMESTAMPDIFF(SECOND, SentAtUtc, ExpiresAtUtc) AS Value FROM MerchantInvitations WHERE AccountId={first}")
                .SingleAsync(cancellation));
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE MerchantInvitations SET SentAtUtc = DATE_SUB(SentAtUtc, INTERVAL 65 SECOND) WHERE AccountId={first}", cancellation);
            await ownerPage.GetByRole(AriaRole.Button, new() { Name = "Resend invitation" }).ClickAsync();
            await Expect(ownerPage.GetByText("The change was saved.")).ToBeVisibleAsync();
            var link = await ReadInvitationAsync(invited.Email!, cancellation);
            Assert.NotEqual(replacedLink, link);

            await LoginAsync(firstTab, invited.Email!);
            await firstTab.GotoAsync(replacedLink);
            await firstTab.GetByRole(AriaRole.Button, new() { Name = "Accept invitation", Exact = true }).ClickAsync();
            await Expect(firstTab.GetByText("The request could not be completed. Check your details or request a new invitation.")).ToBeVisibleAsync();
            await firstTab.GotoAsync(link);
            var acceptance = firstTab.Locator("form:has(button[type=submit])[action*='handler=Accept']");
            await Expect(acceptance).ToBeVisibleAsync();
            await firstTab.EvaluateAsync("""
                async () => {
                    const form = document.querySelector("form[action*='handler=Accept']");
                    const payload = new URLSearchParams(new FormData(form));
                    await Promise.all([1,2].map(() => fetch(form.action, { method: 'POST', body: payload })));
                }
                """);
            Assert.Equal(1, await db.Database.SqlQuery<long>($"SELECT COUNT(*) AS Value FROM MerchantTeamAudit WHERE AccountId={first} AND Action='Accepted'")
                .SingleAsync(cancellation));
            await firstTab.GotoAsync($"/Account/Team/{first}?culture=ar");
            await Expect(firstTab.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
            await secondTab.GotoAsync($"/Account/Team/{second}?culture=en");
            await Expect(secondTab.GetByRole(AriaRole.Button, new() { Name = "Send invitation" })).ToBeVisibleAsync();
            await firstTab.ReloadAsync();
            await Expect(firstTab.Locator("input[name=address]")).ToHaveCountAsync(0);

            await ownerPage.ReloadAsync();
            var member = ownerPage.Locator("article").Filter(new() { HasText = "Second merchant" });
            await member.GetByRole(AriaRole.Button, new() { Name = "Remove member" }).ClickAsync();
            await Expect(ownerPage.GetByText("The change was saved.")).ToBeVisibleAsync();
            await secondTab.ReloadAsync();
            await Expect(secondTab.Locator("#login-password")).ToBeVisibleAsync();
            await LoginAsync(secondTab, invited.Email!);
            await secondTab.GotoAsync($"/Account/Team/{second}?culture=en");
            await Expect(secondTab.GetByRole(AriaRole.Button, new() { Name = "Send invitation" })).ToBeVisibleAsync();
            Assert.Equal(403, (await memberBrowser.APIRequest.GetAsync($"/Account/Team/{first}?tenantId={second}")).Status);

            var newcomerAddress = $"team-new-{Guid.NewGuid():N}@example.invalid";
            var accountCount = await db.Accounts.CountAsync(cancellation);
            await ownerPage.Locator("input[name=address]").FillAsync(newcomerAddress);
            await ownerPage.Locator("form:has(input[name=address]) select[name=role]").SelectOptionAsync("Viewer");
            await ownerPage.GetByRole(AriaRole.Button, new() { Name = "Send invitation" }).ClickAsync();
            await Expect(ownerPage.GetByText("The change was saved.")).ToBeVisibleAsync();
            await using var newcomerBrowser = await browser.NewContextAsync(new() { BaseURL = url });
            var newcomer = await newcomerBrowser.NewPageAsync();
            await newcomer.GotoAsync(await ReadInvitationAsync(newcomerAddress, cancellation));
            await newcomer.Locator("input[name=name]").FillAsync("Independent invited identity");
            await newcomer.Locator("#team-password").FillAsync(Password);
            await newcomer.Locator("#team-confirmation").FillAsync(Password);
            await newcomer.Locator("input[name=consent]").CheckAsync();
            await newcomer.GetByRole(AriaRole.Button, new() { Name = "Accept invitation", Exact = true }).ClickAsync();
            await Expect(newcomer.GetByText("Invitation accepted. You can sign in or open your merchant accounts.")).ToBeVisibleAsync();
            Assert.Equal(accountCount, await db.Accounts.CountAsync(cancellation));
            var created = await db.Users.AsNoTracking().SingleAsync(user => user.Email == newcomerAddress, cancellation);
            Assert.True(created.EmailConfirmed);
            Assert.Equal(1, await db.Database.SqlQuery<long>(
                $"SELECT COUNT(*) AS Value FROM MerchantMemberships WHERE UserId={created.Id} AND AccountId={first} AND Role=5")
                .SingleAsync(cancellation));
        }

        async Task<(RawnaqUser, long)> LegacyMerchantAsync(string name)
        {
            var accountId = await InsertLegacyAccountAsync();
            var address = $"team-{Guid.NewGuid():N}@example.invalid";
            var normalized = address.ToUpperInvariant();
            var stamp = Guid.NewGuid().ToString("N");
            var hash = new PasswordHasher<RawnaqUser>().HashPassword(new RawnaqUser(), Password);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO AspNetUsers (AccountId, Kind, DisplayName, Locale, Theme, IsActive, UserName, NormalizedUserName,
                    Email, NormalizedEmail, EmailConfirmed, PasswordHash, SecurityStamp, PhoneNumberConfirmed,
                    TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
                VALUES ({accountId}, 1, {name}, 'en', 'system', 1, {address}, {normalized}, {address}, {normalized},
                    1, {hash}, {stamp}, 0, 0, 1, 0)
                """, cancellation);
            return (await db.Users.AsNoTracking().SingleAsync(user => user.Email == address, cancellation), accountId);
        }

        async Task<long> InsertLegacyAccountAsync()
        {
            var connection = db.Database.GetDbConnection();
            await connection.OpenAsync(cancellation);
            try
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "INSERT INTO Accounts (CreatedAtUtc, IsActive) VALUES (UTC_TIMESTAMP(6), 1); SELECT LAST_INSERT_ID();";
                return Convert.ToInt64(await command.ExecuteScalarAsync(cancellation), System.Globalization.CultureInfo.InvariantCulture);
            }
            finally
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task LoginAsync(IPage page, string address)
    {
        await page.GotoAsync("/Account/Login?culture=en");
        await page.Locator("#Input_Email").FillAsync(address);
        await page.Locator("#login-password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Your sessions" })).ToBeVisibleAsync();
    }

    private static async Task<string> ReadInvitationAsync(string recipient, CancellationToken cancellationToken)
    {
        var mailbox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rawnaq", "VerificationMail");
        for (var attempt = 0; attempt < 30; attempt++)
        {
            foreach (var file in Directory.Exists(mailbox) ? Directory.EnumerateFiles(mailbox, "*.txt") : [])
            {
                if (File.ReadLines(file).FirstOrDefault() != recipient)
                    continue;
                var link = File.ReadLines(file).Last();
                File.Delete(file);
                return link;
            }
            await Task.Delay(500, cancellationToken);
        }
        throw new InvalidOperationException("The local mailbox did not receive the synthetic invitation.");
    }
}
