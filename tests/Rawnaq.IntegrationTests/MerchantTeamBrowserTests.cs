using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
using Rawnaq.Application.Storage;
using Rawnaq.Domain.Accounts;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Infrastructure.Projects;
using SkiaSharp;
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
        await using var db = new RawnaqDbContext(TestDatabase.Options(migration.ConnectionString));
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
        await using var db = new RawnaqDbContext(TestDatabase.Options(nonPooled.ConnectionString));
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
            var rejection = await TestDatabase.AssertServerErrorAsync(() =>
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

            await CheckProjectNavigationAsync(ownerPage, firstTab, secondTab, application.Services.GetRequiredService<IFileStorage>());

            await firstTab.GotoAsync($"/Account/Team/{first}?culture=ar");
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

        async Task CheckProjectNavigationAsync(IPage ownerPage, IPage firstTab, IPage secondTab, IFileStorage storage)
        {
            const string firstWorkspace = "First catalog workspace";
            const string secondWorkspace = "Second catalog workspace";
            await db.Accounts.Where(account => account.Id == first)
                .ExecuteUpdateAsync(update => update.SetProperty(account => account.DisplayName, firstWorkspace), cancellation);
            await db.Accounts.Where(account => account.Id == second)
                .ExecuteUpdateAsync(update => update.SetProperty(account => account.DisplayName, secondWorkspace), cancellation);
            var ownerEmpty = ownerPage.Locator(".project-empty");
            await ownerPage.GotoAsync($"/Account/Projects/{first}?culture=en");
            await Expect(ownerEmpty.GetByRole(AriaRole.Heading, new() { Name = "No active stores" })).ToBeVisibleAsync();
            await Expect(ownerEmpty.Locator("a")).ToHaveAttributeAsync("href", new Regex($"/Account/Stores/{first}/edit", RegexOptions.IgnoreCase));

            var empty = firstTab.Locator(".project-empty");
            await firstTab.GotoAsync($"/Account/Projects/{first}/setup?culture=ar");
            await Expect(empty.GetByRole(AriaRole.Heading, new() { Name = "لا توجد متاجر نشطة" })).ToBeVisibleAsync();
            await Expect(empty.GetByText("اطلب من مالك مساحة العمل أو مديرها إنشاء متجر أو استعادته.")).ToBeVisibleAsync();
            await Expect(empty.Locator("a[href*='/Stores/']")).ToHaveCountAsync(0);
            var now = DateTime.UtcNow;
            var firstStore = new Store(first, Guid.NewGuid(), "First store", now);
            var secondStore = new Store(second, Guid.NewGuid(), "Second store", now);
            db.Stores.AddRange(firstStore, secondStore);
            await db.SaveChangesAsync(cancellation);
            Project? project = null;
            try
            {
                project = new Project(first, firstStore.Id, owner.Id, Guid.NewGuid(), "Workspace navigation fixture",
                    null, firstStore.Profile, now);
                db.Add(project);
                await db.SaveChangesAsync(cancellation);

                var sidebar = firstTab.Locator("#dashboard-sidebar");
                var projects = sidebar.GetByRole(AriaRole.Link, new() { Name = "المشاريع", Exact = true });
                var workspaceContext = firstTab.Locator("[data-project-workspace]");
                var storeContext = firstTab.Locator("[data-project-store]");
                var breadcrumbs = firstTab.Locator("[data-project-breadcrumbs]");
                var currentCrumb = breadcrumbs.Locator("[aria-current=page]");
                await projects.ClickAsync();
                Assert.Equal($"/Account/Projects/{first}", new Uri(firstTab.Url).AbsolutePath);
                await Expect(projects).ToHaveAttributeAsync("aria-current", "page");
                await Expect(workspaceContext).ToHaveTextAsync(firstWorkspace);
                await Expect(workspaceContext).ToHaveAttributeAsync("href", new Regex($@"/Account/TenantSettings/{first}(\?|$)"));
                await Expect(storeContext).ToHaveCountAsync(0);
                await Expect(currentCrumb).ToHaveTextAsync("المشاريع");
                var card = firstTab.Locator("article.project-card");
                await Expect(card).ToContainTextAsync(project.Name);
                await Expect(card).ToContainTextAsync(firstStore.Name);
                await Expect(card.Locator("dd")).ToHaveTextAsync(new[] { new Regex("^[0٠]$"), new Regex("^[0٠]$") });
                await Expect(card.Locator("[data-project-status=Draft]")).ToHaveTextAsync("مسودة");
                var cardActions = card.Locator(".project-action-menu");
                await cardActions.Locator("summary").ClickAsync();
                await Expect(cardActions.Locator($"a[href^='/Account/Projects/{first}/setup/{project.Id}']")).ToBeVisibleAsync();
                await Expect(cardActions.Locator("a[href$='#project-status-action']")).ToBeVisibleAsync();
                await firstTab.Keyboard.PressAsync("Escape");
                await Expect(cardActions.Locator("a[href$='#project-status-action']")).ToBeHiddenAsync();

                await firstTab.GotoAsync($"/Account/Projects/{first}?storeId={firstStore.Id}&culture=ar");
                await Expect(storeContext).ToHaveTextAsync(firstStore.Name);
                await firstTab.GetByRole(AriaRole.Link, new() { Name = "جدول", Exact = true }).ClickAsync();
                await Expect(firstTab.Locator(".records-server-paged")).ToContainTextAsync(project.Name);
                await Expect(firstTab.Locator(".records-server-paged [data-project-status=Draft]")).ToHaveTextAsync("مسودة");
                await Expect(storeContext).ToHaveTextAsync(firstStore.Name);
                await Expect(firstTab.Locator(".records-server-paged [data-project-resume=Preferences]")).ToBeVisibleAsync();
                var tableActions = firstTab.Locator(".records-server-paged .project-action-menu");
                await tableActions.Locator("summary").ClickAsync();
                await Expect(tableActions.Locator("a[href$='#project-status-action']")).ToBeVisibleAsync();
                await firstTab.GetByRole(AriaRole.Link, new() { Name = "بطاقات", Exact = true }).ClickAsync();
                await Expect(card).ToContainTextAsync(project.Name);
                await Expect(storeContext).ToHaveTextAsync(firstStore.Name);
                await firstTab.GotoAsync($"/Account/Projects/{first}?storeId={secondStore.Id}&culture=ar");
                await Expect(storeContext).ToHaveCountAsync(0);

                await firstTab.GotoAsync($"/Account/Projects/{first}?view=table&search=no-such-project&culture=en");
                await Expect(empty.GetByRole(AriaRole.Heading, new() { Name = "No projects match your filters" })).ToBeVisibleAsync();
                await empty.GetByRole(AriaRole.Link, new() { Name = "Clear filters" }).ClickAsync();
                await Expect(firstTab.Locator(".records-server-paged")).ToContainTextAsync(project.Name);
                Assert.Contains("view=table", new Uri(firstTab.Url).Query);

                await firstTab.GotoAsync($"/Account/Projects/{first}/setup?storeSearch=no-such-store&culture=en");
                await Expect(empty.GetByRole(AriaRole.Heading, new() { Name = "No active stores match your search" })).ToBeVisibleAsync();
                await empty.GetByRole(AriaRole.Link, new() { Name = "Clear filters" }).ClickAsync();
                await Expect(firstTab.Locator("select[name='Input.StoreId']")).ToContainTextAsync(firstStore.Name);

                await firstTab.GotoAsync($"/Account/Projects/{first}/setup?storeId={firstStore.Id}&culture=ar");
                await Expect(storeContext).ToHaveTextAsync(firstStore.Name);
                await Expect(currentCrumb).ToHaveTextAsync("إنشاء مشروع");
                await Expect(firstTab.Locator("[data-project-step=Information] [aria-current=step]")).ToBeVisibleAsync();
                await Expect(firstTab.Locator("[data-project-step=Upload] a")).ToHaveCountAsync(0);

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}?storeId={secondStore.Id}&culture=ar");
                await Expect(storeContext).ToHaveTextAsync(firstStore.Name);
                await Expect(currentCrumb).ToHaveTextAsync(project.Name);
                await Expect(firstTab.Locator(".ws-heading [data-project-resume=Preferences]")).ToBeVisibleAsync();
                await Expect(firstTab.Locator(".ws-heading [data-project-status=Draft]")).ToHaveTextAsync("مسودة");
                var storeUrl = await storeContext.GetAttributeAsync("href");
                Assert.NotNull(storeUrl);
                Assert.Equal($"/Account/Stores/{first}/{firstStore.Id}", new Uri(new Uri(firstTab.Url), storeUrl).AbsolutePath);
                await breadcrumbs.GetByRole(AriaRole.Link, new() { Name = "المشاريع", Exact = true }).ClickAsync();
                Assert.Equal($"/Account/Projects/{first}", new Uri(firstTab.Url).AbsolutePath);
                Assert.Contains($"storeId={firstStore.Id}", new Uri(firstTab.Url).Query);
                Assert.Contains("culture=ar", new Uri(firstTab.Url).Query);
                await Expect(storeContext).ToHaveTextAsync(firstStore.Name);
                Assert.Equal(404, (await firstTab.Context.APIRequest.GetAsync($"/Account/Projects/{second}/{project.Id}?culture=en")).Status);
                Assert.Equal(404, (await firstTab.Context.APIRequest.GetAsync($"/Account/Projects/{second}/{project.Id}?handler=Resume&culture=en")).Status);
                var switcher = sidebar.Locator(".ws-switch");
                await switcher.Locator("summary").ClickAsync();
                await switcher.Locator($"a[href^='/Account/Projects/{second}?']").ClickAsync();
                Assert.Equal($"/Account/Projects/{second}", new Uri(firstTab.Url).AbsolutePath);
                await Expect(firstTab.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
                await Expect(projects).ToHaveAttributeAsync("aria-current", "page");
                await Expect(workspaceContext).ToHaveTextAsync(secondWorkspace);
                await Expect(storeContext).ToHaveCountAsync(0);
                await Expect(empty.Locator($"a[href^='/Account/Projects/{second}/setup']")).ToBeVisibleAsync();
                Assert.Equal($"/Account/Team/{second}", new Uri(secondTab.Url).AbsolutePath);

                await firstTab.GotoAsync($"/Account/Projects/{first}?culture=ar");
                var resume = card.Locator("[data-project-resume]");
                var resumeLink = await resume.GetAttributeAsync("href");
                Assert.NotNull(resumeLink);
                await resume.ClickAsync();
                await Expect(firstTab.Locator("[data-project-step=Preferences] [aria-current=step]")).ToBeVisibleAsync();
                await Expect(currentCrumb).ToHaveTextAsync("تفضيلات التحسين");
                await Expect(breadcrumbs.GetByRole(AriaRole.Link, new() { Name = project.Name, Exact = true })).ToBeVisibleAsync();
                var preferences = firstTab.Locator("form[action*='handler=Preferences']");
                await Expect(preferences.Locator("select[name='Preferences.Language']")).ToBeVisibleAsync();
                var moreBrand = preferences.Locator("[data-project-more-brand]");
                await Expect(moreBrand.Locator("input[name='Preferences.PrimaryColor']")).ToBeHiddenAsync();
                await moreBrand.Locator("summary").ClickAsync();
                await Expect(moreBrand.Locator("input[name='Preferences.PrimaryColor']")).ToBeVisibleAsync();
                await preferences.Locator("input[value=RemoveBackground]").CheckAsync();
                await preferences.Locator("button[type=submit]").ClickAsync();
                await Expect(firstTab.Locator("[data-project-step=Upload] [aria-current=step]")).ToBeVisibleAsync();
                await Expect(currentCrumb).ToHaveTextAsync("رفع الملفات");
                await Expect(firstTab.Locator("[data-project-saved-count]")).ToHaveTextAsync(new Regex("^[0٠]$"));
                await Expect(firstTab.Locator("[data-project-mapping-progress]")).ToBeHiddenAsync();
                await Expect(empty.Locator("a[href='#project-upload']")).ToBeVisibleAsync();

                await firstTab.GotoAsync(new Uri(new Uri(firstTab.Url), resumeLink).AbsoluteUri);
                await Expect(firstTab.Locator("[data-project-step=Upload] [aria-current=step]")).ToBeVisibleAsync();
                await firstTab.GotoAsync($"/Account/Projects/{first}?culture=ar");
                await Expect(resume).ToHaveAttributeAsync("data-project-resume", "Upload");
                await resume.ClickAsync();
                await Expect(firstTab.Locator("[data-project-step=Upload] [aria-current=step]")).ToBeVisibleAsync();
                await firstTab.Locator("[data-project-step=Mapping] a").ClickAsync();
                await Expect(firstTab.Locator("[data-project-step=Mapping] [aria-current=step]")).ToBeVisibleAsync();
                await Expect(currentCrumb).ToHaveTextAsync("ربط البيانات والصور");
                await Expect(empty.GetByRole(AriaRole.Heading, new() { Name = "لا يوجد جدول بيانات لتعيين أعمدته" })).ToBeVisibleAsync();
                await firstTab.GetByRole(AriaRole.Link, new() { Name = "المتابعة إلى مراجعة المنتجات", Exact = true }).ClickAsync();
                await Expect(firstTab.Locator("[data-project-step=Review] [aria-current=step]")).ToBeVisibleAsync();
                await Expect(currentCrumb).ToHaveTextAsync("مراجعة المنتجات المستوردة");
                await Expect(firstTab.Locator("[data-project-saved-count]")).ToHaveTextAsync(new Regex("^[0٠]$"));
                await Expect(empty.GetByRole(AriaRole.Heading, new() { Name = "لا توجد منتجات بعد" })).ToBeVisibleAsync();
                await Expect(empty.Locator("a[href*='/product?']")).ToBeVisibleAsync();
                await Expect(firstTab.Locator("form[action*='handler=Confirm']")).ToHaveCountAsync(0);

                await firstTab.Locator("[data-project-step=Upload] a").ClickAsync();
                await firstTab.Locator("#project-upload").SetInputFilesAsync(new FilePayload
                {
                    Name = "mapping-preview.csv",
                    MimeType = "text/csv",
                    Buffer = Encoding.UTF8.GetBytes($"SKU,اسم المنتج\n{new string('X', 180)},عطر الورد")
                });
                await firstTab.Locator("[data-project-upload] button[type=submit]").ClickAsync();
                await Expect(firstTab.Locator("[data-project-saved-count]")).ToHaveTextAsync(new Regex("^[1١]$"));
                await Expect(firstTab.Locator("[data-project-empty-files]")).ToBeHiddenAsync();
                await Expect(firstTab.Locator("[data-project-refresh]")).ToBeVisibleAsync();
                await Expect(firstTab.Locator("[data-project-continue-mapping]")).ToBeVisibleAsync();
                await projects.ClickAsync();
                await Expect(resume).ToHaveAttributeAsync("data-project-resume", "Mapping");
                await resume.ClickAsync();
                var mapping = firstTab.Locator(".project-mapping-table");
                var target = mapping.Locator("select[name='mapping[0]']");
                await firstTab.SetViewportSizeAsync(1360, 900);
                await Expect(mapping).ToHaveCSSAsync("display", "table");
                await Expect(target).ToHaveValueAsync("Sku");
                var mappingFeedback = firstTab.Locator("[data-project-mapping-feedback]");
                await target.SelectOptionAsync("Name");
                await Expect(target).ToHaveAttributeAsync("aria-invalid", "true");
                await Expect(mappingFeedback).ToBeVisibleAsync();
                await target.SelectOptionAsync("Identifier");
                await Expect(mappingFeedback).ToBeHiddenAsync();
                await firstTab.SetViewportSizeAsync(390, 844);
                await Expect(mapping).ToHaveCSSAsync("display", "block");
                await Expect(mapping.GetByText("قيم العينة", new() { Exact = true }).Last).ToBeVisibleAsync();
                await Expect(target).ToHaveValueAsync("Identifier");
                Assert.True(await firstTab.Locator(".project-mapping-scroll").EvaluateAsync<bool>("area => area.scrollWidth <= area.clientWidth"));
                await target.SelectOptionAsync("Sku");

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}?section=mapping&culture=en");
                await Expect(firstTab.Locator("html")).ToHaveAttributeAsync("dir", "ltr");
                await Expect(mapping).ToHaveCSSAsync("display", "block");
                await Expect(mapping.GetByText("Sample values", new() { Exact = true }).Last).ToBeVisibleAsync();
                Assert.True(await firstTab.Locator(".project-mapping-scroll").EvaluateAsync<bool>("area => area.scrollWidth <= area.clientWidth"));

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}/images?culture=en");
                await Expect(empty.GetByRole(AriaRole.Heading, new() { Name = "No images uploaded yet" })).ToBeVisibleAsync();
                await empty.Locator("a[href*='section=upload']").ClickAsync();
                await Expect(firstTab.Locator("[data-project-upload]")).ToBeVisibleAsync();
                using var bitmap = new SKBitmap(400, 200);
                bitmap.Erase(SKColors.Blue);
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
                await firstTab.Locator("#project-upload").SetInputFilesAsync(new FilePayload
                    { Name = "example.png", MimeType = "image/png", Buffer = png.ToArray() });
                await firstTab.Locator("[data-project-upload] button[type=submit]").ClickAsync();
                await Expect(firstTab.Locator("[data-project-saved-count]")).ToHaveTextAsync("2");
                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}/images?culture=ar");
                var thumbnail = firstTab.Locator(".project-thumbnail[data-project-image-preview]");
                var preview = firstTab.Locator("[data-project-preview]");
                await Expect(thumbnail.Locator(".project-thumbnail-image")).ToHaveAttributeAsync("src", new Regex("handler=Thumbnail"));
                await Expect(preview.Locator("img")).ToHaveCountAsync(0);
                await thumbnail.ClickAsync();
                await Expect(preview).ToBeVisibleAsync();
                await Expect(preview.Locator("img")).ToBeVisibleAsync();
                Assert.Equal(400, await preview.Locator("img").EvaluateAsync<int>("image => image.naturalWidth"));
                await Expect(preview.Locator("[data-preview-download]")).ToHaveAttributeAsync("href", new Regex("download=True", RegexOptions.IgnoreCase));
                await firstTab.Keyboard.PressAsync("Escape");
                await Expect(preview).ToBeHiddenAsync();
                await Expect(thumbnail).ToBeFocusedAsync();

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}/images?culture=en");
                var imageActions = firstTab.Locator(".project-image-heading .project-action-menu");
                await imageActions.Locator("summary").ClickAsync();
                await imageActions.GetByRole(AriaRole.Link, new() { Name = "Image preview" }).ClickAsync();
                await Expect(preview).ToBeVisibleAsync();
                await firstTab.Keyboard.PressAsync("Escape");
                await Expect(imageActions.Locator("summary")).ToBeFocusedAsync();

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}/product?culture=en");
                await Expect(currentCrumb).ToHaveTextAsync("Add product");
                var moreProduct = firstTab.Locator("[data-project-more-product]");
                await Expect(moreProduct.Locator("#product-Weight")).ToBeHiddenAsync();
                await moreProduct.Locator("summary").ClickAsync();
                await Expect(moreProduct.Locator("#product-Weight")).ToBeVisibleAsync();
                await firstTab.Locator("#product-Name").FillAsync("Action test product");
                await firstTab.Locator("#product-Sku").FillAsync("MENU-01");
                await firstTab.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
                await Expect(firstTab.Locator(".records-server-paged")).ToContainTextAsync("Action test product");
                await firstTab.Locator(".records-server-paged").GetByRole(AriaRole.Link, new() { Name = "Action test product", Exact = true }).ClickAsync();
                await Expect(currentCrumb).ToHaveTextAsync("Action test product");
                var productPath = new Uri(firstTab.Url).AbsolutePath;
                await breadcrumbs.GetByRole(AriaRole.Link, new() { Name = "Review imported products", Exact = true }).ClickAsync();
                await Expect(currentCrumb).ToHaveTextAsync("Review imported products");

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}/images?culture=en");
                await imageActions.Locator("summary").ClickAsync();
                await imageActions.GetByRole(AriaRole.Link, new() { Name = "Assign image" }).ClickAsync();
                var assignment = firstTab.Locator("#assignment-product");
                var option = await assignment.Locator("option").Filter(new() { HasText = "Action test product" }).GetAttributeAsync("value");
                Assert.NotNull(option);
                await assignment.SelectOptionAsync(option);
                await firstTab.Locator("form[action*='handler=Change']:has(#assignment-product)")
                    .GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
                await imageActions.Locator("summary").ClickAsync();
                await imageActions.GetByRole(AriaRole.Button, new() { Name = "Set as primary image" }).ClickAsync();
                await Expect(firstTab.Locator(".project-image-heading").GetByText("Primary image", new() { Exact = true })).ToBeVisibleAsync();

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}/images?productId={option}&culture=en");
                await Expect(currentCrumb).ToHaveTextAsync("Manage images");
                Assert.True(await breadcrumbs.EvaluateAsync<bool>("trail => trail.scrollWidth <= trail.clientWidth"));
                await breadcrumbs.GetByRole(AriaRole.Link, new() { Name = "Action test product", Exact = true }).ClickAsync();
                Assert.Equal(productPath, new Uri(firstTab.Url).AbsolutePath);

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}/products?search=MENU-01&culture=en");
                var productActions = firstTab.Locator(".records-server-paged .project-action-menu");
                var confirmation = firstTab.Locator("[data-action-confirm]");
                await productActions.Locator("summary").ClickAsync();
                await productActions.GetByRole(AriaRole.Button, new() { Name = "Remove product" }).ClickAsync();
                await Expect(confirmation).ToContainTextAsync("Action test product");
                await confirmation.Locator("button[value=cancel]").ClickAsync();
                await Expect(productActions.Locator("summary")).ToBeFocusedAsync();
                await Expect(firstTab.Locator(".records-server-paged")).ToContainTextAsync("Action test product");

                var confirmImport = firstTab.Locator("form[action*='handler=Confirm'] button");
                await Expect(confirmImport).ToHaveCountAsync(0);
                await Expect(firstTab.GetByRole(AriaRole.Link, new() { Name = "Match the next spreadsheet", Exact = true })).ToBeVisibleAsync();

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}?culture=en");
                var statusAction = firstTab.Locator("#project-status-action");
                var statusDialog = firstTab.Locator("#project-status-dialog");
                await statusAction.ClickAsync();
                await Expect(statusDialog.Locator("[data-ws-close]")).ToBeFocusedAsync();
                await firstTab.Keyboard.PressAsync("Escape");
                await Expect(statusAction).ToBeFocusedAsync();
                await statusAction.ClickAsync();
                await statusDialog.Locator("button[type=submit]").ClickAsync();
                await Expect(firstTab.Locator("[data-project-status=Archived]")).ToBeVisibleAsync();
                await firstTab.GotoAsync(new Uri(new Uri(firstTab.Url), resumeLink).AbsoluteUri);
                await Expect(firstTab.Locator("[data-project-status=Archived]")).ToBeVisibleAsync();
                await Expect(firstTab.Locator("[data-project-resume]")).ToHaveCountAsync(0);
                await statusAction.ClickAsync();
                await statusDialog.Locator("button[type=submit]").ClickAsync();
                await Expect(firstTab.Locator("[data-project-status=Archived]")).ToHaveCountAsync(0);

                await firstTab.GotoAsync($"/Account/Projects/{first}/{project.Id}?section=upload&culture=en");
                var uploadForm = firstTab.Locator("[data-project-upload]");
                var uploadButton = uploadForm.Locator("button[type=submit]");
                var uploadInput = uploadForm.Locator("input[type=file]");
                var replacement = uploadForm.Locator("#replacement");
                await Expect(replacement).ToBeHiddenAsync();
                await uploadForm.Locator("[data-project-replacement-options] summary").ClickAsync();
                await replacement.SelectOptionAsync(new SelectOptionValue { Label = "example.png" });
                await uploadInput.SetInputFilesAsync(new FilePayload
                    { Name = "replacement.png", MimeType = "image/png", Buffer = png.ToArray() });
                await uploadButton.ClickAsync();
                await Expect(confirmation.Locator("[data-confirm-record]")).ToHaveTextAsync("example.png");
                await firstTab.Keyboard.PressAsync("Escape");
                await Expect(uploadButton).ToBeFocusedAsync();
                Assert.Equal("replacement.png", await uploadInput.EvaluateAsync<string>("input => input.files[0].name"));
                await Expect(firstTab.Locator(".project-file-list")).Not.ToContainTextAsync("replacement.png");
                var unconfirmedTransfer = await uploadForm.EvaluateAsync<int>("""
                    async form => {
                        const fields = new FormData(form);
                        const url = new URL(form.dataset.transfer, location.href);
                        url.searchParams.set('operation', crypto.randomUUID());
                        url.searchParams.set('replacement', fields.get('replacement'));
                        url.searchParams.set('name', fields.get('Upload').name);
                        const response = await fetch(url, {
                            method: 'POST',
                            headers: { RequestVerificationToken: fields.get('__RequestVerificationToken') },
                            body: fields.get('Upload')
                        });
                        return response.status;
                    }
                    """);
                Assert.Equal(400, unconfirmedTransfer);
                await uploadButton.ClickAsync();
                await confirmation.Locator("button[value=continue]").ClickAsync();
                await Expect(firstTab.Locator("[data-project-upload-results] [data-tone=success]")).ToContainTextAsync("replacement.png");
                await firstTab.Locator("[data-project-refresh]").ClickAsync();
                await Expect(firstTab.Locator(".project-file-list")).ToContainTextAsync("replacement.png");
                await Expect(firstTab.Locator(".project-file-list")).Not.ToContainTextAsync("example.png");
                await firstTab.Locator("[data-project-step=Mapping] a").ClickAsync();
                await firstTab.Locator(".project-mapping-table select[name='mapping[0]']").SelectOptionAsync("0");
                await firstTab.Locator("form[action*='handler=Map'] button[type=submit]").ClickAsync();
                await Expect(currentCrumb).ToHaveTextAsync("Review imported products");
                await firstTab.GotoAsync($"/Account/Projects/{first}?culture=en");
                await Expect(resume).ToHaveAttributeAsync("data-project-resume", "Review");
                await resume.ClickAsync();
                await Expect(currentCrumb).ToHaveTextAsync("Review imported products");
                await confirmImport.ClickAsync();
                await Expect(confirmation).ToContainTextAsync("Product count is 2 and image count is 1.");
                await Expect(confirmation.Locator("[data-confirm-record]")).ToHaveTextAsync(project.Name);
                await firstTab.Keyboard.PressAsync("Escape");
                await Expect(confirmImport).ToBeFocusedAsync();
                await firstTab.SetViewportSizeAsync(1360, 900);
            }
            finally
            {
                if (project is { Id: > 0 })
                {
                    var images = db.Set<CatalogImage>().Where(image => image.AccountId == first && image.ProjectId == project.Id);
                    foreach (var key in await images.Select(image => image.StorageKey).ToListAsync(cancellation))
                        await storage.DeleteAsync(ImportFiles.ThumbnailKey(key), cancellation);
                    await images.ExecuteDeleteAsync(cancellation);
                    await db.Set<CatalogMatchKey>().Where(key => key.AccountId == first && key.ProjectId == project.Id).ExecuteDeleteAsync(cancellation);
                    await db.Set<CatalogProduct>().Where(product => product.AccountId == first && product.ProjectId == project.Id).ExecuteDeleteAsync(cancellation);
                    var uploads = db.Set<CatalogUpload>().Where(file => file.AccountId == first && file.ProjectId == project.Id);
                    foreach (var key in await uploads.Select(file => file.StorageKey).ToListAsync(cancellation))
                        await storage.DeleteAsync(key, cancellation);
                    await uploads.ExecuteDeleteAsync(cancellation);
                    await db.Entry(project).ReloadAsync(cancellation);
                    db.Remove(project);
                }
                db.Stores.RemoveRange(firstStore, secondStore);
                await db.SaveChangesAsync(cancellation);
            }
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
