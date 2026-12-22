using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Application.Projects;
using Rawnaq.Application.Storage;
using Rawnaq.Domain.Accounts;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Billing;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Infrastructure.Projects;
using SkiaSharp;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class WalletAndPricingTests
{
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;

    [Fact]
    public void Ledger_balance_rules_keep_trial_allowance_separate_and_reject_negative_balances()
    {
        var wallet = new CreditWallet(1);
        wallet.Apply(CreditKind.Purchase, 500);
        wallet.Apply(CreditKind.Reservation, 500);
        Assert.Throws<InvalidOperationException>(() => wallet.Apply(CreditKind.Reservation, 1));
        wallet.Apply(CreditKind.Consumption, 420);
        wallet.Apply(CreditKind.ReservationRelease, 80);
        wallet.Apply(CreditKind.TrialGrant, 3);
        wallet.Apply(CreditKind.Refund, 20);
        Assert.Equal(100, wallet.Available);
        Assert.Equal(0, wallet.Reserved);
        Assert.Equal(500, wallet.Purchased);
        Assert.Equal(420, wallet.Consumed);
        Assert.Equal(20, wallet.Refunded);
        Assert.Throws<InvalidOperationException>(() => wallet.Apply(CreditKind.AdministrativeAdjustment, -101));
        Assert.Equal(100, wallet.Available);
    }

    [Fact(Skip = "Dedicated isolated database credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task Financial_lifecycle_is_atomic_idempotent_isolated_and_auditable()
    {
        var token = TestContext.Current.CancellationToken;
        var ddl = RegistrationDatabaseTests.ReadConnection(RegistrationDatabaseTests.MigrationVariable);
        var runtime = RegistrationDatabaseTests.ReadConnection(RegistrationDatabaseTests.RuntimeVariable);
        Assert.NotEqual(ddl.UserID, runtime.UserID);
        await using var db = new RawnaqDbContext(TestDatabase.Options(ddl.ConnectionString));
        await db.Database.MigrateAsync("20261216120000_ProjectCatalogIntake", token);
        var first = new Account();
        first.Rename("Wallet fixture one");
        var second = new Account();
        second.Rename("Wallet fixture two");
        db.Accounts.AddRange(first, second);
        await db.SaveChangesAsync(token);
        await db.Database.MigrateAsync(token);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(2, await db.Set<CreditWallet>().CountAsync(row => row.AccountId == first.Id || row.AccountId == second.Id, token));
        Assert.All(await db.Set<CreditWallet>().Where(row => row.AccountId == first.Id || row.AccountId == second.Id).ToListAsync(token),
            wallet => Assert.Equal(0, wallet.Available));
        Assert.Equal(15, await db.Set<ServicePrice>().CountAsync(row => row.Service <= BillingService.BilingualContent &&
            !row.Active && row.Credits == null, token));
        await DatabaseSeeder.SeedAsync(db, token);

        var clock = new FixtureClock(DateTimeOffset.UtcNow);
        var privateStorage = new FixtureStorage();
        var services = new ServiceCollection();
        services.AddLogging().AddDataProtection();
        services.AddSingleton<IConfiguration>(TestDatabase.Configuration);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IFileStorage>(privateStorage);
        services.AddSingleton<IEmailService, FixtureEmail>();
        services.AddInfrastructure(runtime.ConnectionString);
        services.AddScoped<IAuthenticationService, FixtureAuthentication>();
        await using var provider = services.BuildServiceProvider();

        async Task<(long Id, ClaimsPrincipal Principal)> AddActor(string? staffRole, MerchantRole? merchantRole,
            long workspace, bool verified = true, bool consume = false)
        {
            await using var scope = provider.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            var address = $"{Guid.NewGuid():N}@example.invalid";
            var user = new RawnaqUser { Kind = staffRole is null ? UserKind.Merchant : UserKind.Staff, Email = address,
                UserName = address, DisplayName = address, EmailConfirmed = true, TwoFactorEnabled = staffRole is not null };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            if (staffRole is not null) Assert.True((await users.AddToRoleAsync(user, staffRole)).Succeeded);
            if (merchantRole is { } role)
                db.MerchantMemberships.Add(new() { AccountId = workspace, UserId = user.Id, Role = role, Consume = consume, JoinedAtUtc = clock.Utc });
            var key = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
            var session = Guid.NewGuid();
            var properties = new AuthenticationProperties(new Dictionary<string, string?> { [IdentitySessionEvents.SecretKey] = key });
            db.AccountSessions.Add(new() { Id = session, UserId = user.Id, CreatedAtUtc = clock.Utc, LastActiveAtUtc = clock.Utc,
                ExpiresAtUtc = clock.Utc.AddHours(3), SecretHash = IdentitySessionEvents.SecretHash(properties)!, Device = "Other", Browser = "Other" });
            if (staffRole is not null && verified) db.PlatformSessionVerifications.Add(new() { SessionId = session, VerifiedAtUtc = clock.Utc });
            await db.SaveChangesAsync(token);
            return (user.Id, new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(staffRole is null ? IdentityAccess.MerchantClaim : IdentityAccess.StaffMfaClaim, "true"),
                new Claim(users.Options.ClaimsIdentity.SecurityStampClaimType, user.SecurityStamp!),
                new Claim("fixture-session", key)
            ], "BillingFixture")));
        }

        async Task<T> As<TPort, T>(ClaimsPrincipal? actor, Func<TPort, Task<T>> action) where TPort : notnull
        {
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            context.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = actor ?? new() };
            try { return await action(scope.ServiceProvider.GetRequiredService<TPort>()); }
            finally { context.HttpContext = null; }
        }

        var owner = await AddActor(null, MerchantRole.Owner, first.Id);
        var delegateEditor = await AddActor(null, MerchantRole.Editor, first.Id, consume: true);
        var viewer = await AddActor(null, MerchantRole.Viewer, first.Id);
        var outsider = await AddActor(null, MerchantRole.Owner, second.Id);
        var admin = await AddActor(PlatformAccess.SuperAdmin, null, 0);
        var finance = await AddActor(PlatformAccess.Finance, null, 0);
        var staleStaff = await AddActor(PlatformAccess.Finance, null, 0, verified: false);
        db.MerchantMemberships.Add(new() { AccountId = second.Id, UserId = owner.Id, Role = MerchantRole.Manager, JoinedAtUtc = clock.Utc });
        await db.SaveChangesAsync(token);

        Task<T> Merchant<T>(Func<IMerchantBilling, Task<T>> action) => As(owner.Principal, action);
        Task<T> Staff<T>(Func<IFinanceAdministration, Task<T>> action) => As(admin.Principal, action);
        Task<T> Finance<T>(Func<IFinanceAdministration, Task<T>> action) => As(finance.Principal, action);
        Task<T> Worker<T>(Func<IProcessingCredits, Task<T>> action) => As(null, action);
        async Task<WalletTotals> Balance(long workspace) => (await Merchant(port => port.WalletAsync(workspace, token)))!.Totals!;

        var creation = Guid.NewGuid();
        var newWorkspace = await As<IAccountSettings, long?>(owner.Principal,
            port => port.CreateWorkspaceAsync("New billing fixture", creation, token));
        Assert.NotNull(newWorkspace);
        Assert.Equal(newWorkspace, await As<IAccountSettings, long?>(owner.Principal,
            port => port.CreateWorkspaceAsync("New billing fixture", creation, token)));
        Assert.Equal(new WalletTotals(0, 0, 0, 0, 0, 0), await Balance(newWorkspace.Value));

        var packageInput = new PackageInput("باقة اختبار", "Fixture package", null, null, 190, 10, 12.3456m, "EGP",
            1, true, false, null, null, Guid.Empty);
        var methodInput = new PaymentChannelInput("اختبار", "Fixture transfer", "بيانات الاختبار", "Isolated fixture instructions", true, Guid.Empty);
        Assert.Equal("Billing.Reverify", (await As<IFinanceAdministration, BillingResult>(staleStaff.Principal,
            port => port.SavePackageAsync(null, packageInput, token))).Error);
        Assert.True((await Finance(port => port.SavePackageAsync(null, packageInput, token))).Succeeded);
        Assert.True((await Staff(port => port.SaveChannelAsync(null, methodInput, token))).Succeeded);
        Assert.Null(await As<IMerchantBilling, WalletView?>(viewer.Principal, port => port.WalletAsync(first.Id, token)));
        Assert.Null(await As<IMerchantBilling, BillingPage<CreditEntry>?>(outsider.Principal, port => port.HistoryAsync(first.Id, new(), token)));
        var editorWallet = await As<IMerchantBilling, WalletView?>(delegateEditor.Principal, port => port.WalletAsync(first.Id, token));
        Assert.True(editorWallet!.Access.Consume);
        Assert.Null(editorWallet.Totals);
        Assert.False(editorWallet.Trial.Eligible);
        Assert.Equal("Billing.Reverify", (await Finance(port =>
            port.AdjustAsync(first.Id, CreditKind.ManualTopUp, 15, "Synthetic", Guid.NewGuid(), token))).Error);

        var package = Assert.Single(await Merchant(port => port.PackagesAsync(first.Id, token)));
        var method = Assert.Single(await Merchant(port => port.ChannelsAsync(first.Id, token)));
        var purchaseInput = new PurchaseInput(package.Id, package.Package.Version, method.Id, method.Settings.Version, "fixture 771", Guid.NewGuid());
        using var image = Receipt();
        var purchase = await Merchant(port => port.RequestAsync(first.Id, purchaseInput, new("receipt.png", image), token));
        Assert.True(purchase.Succeeded, purchase.Error);
        var purchaseId = purchase.Id!.Value;
        Assert.Equal(purchaseId, (await Merchant(port => port.RequestAsync(first.Id, purchaseInput, null, token))).Id);
        Assert.Equal("Billing.ReferencePending", (await Merchant(port => port.RequestAsync(first.Id,
            purchaseInput with { Request = Guid.NewGuid(), PaymentReference = "FIXTURE771" }, null, token))).Error);
        Assert.Equal("Billing.Conflict", (await Merchant(port => port.RequestAsync(first.Id,
            purchaseInput with { PaymentReference = "different" }, null, token))).Error);
        var approvalsId = purchaseId;
        Assert.Equal("Billing.Reverify", (await As<IFinanceAdministration, BillingResult>(staleStaff.Principal,
            port => port.DecideAsync(approvalsId, true, "Verified", token))).Error);
        Assert.Null(await As<IMerchantBilling, PaymentReceipt?>(outsider.Principal, port => port.ReceiptAsync(second.Id, purchaseId, token)));
        Assert.Null(await As<IFinanceAdministration, PaymentReceipt?>(staleStaff.Principal, port => port.ReceiptAsync(purchaseId, token)));
        var receipt = await Finance(port => port.ReceiptAsync(purchaseId, token));
        Assert.NotNull(receipt);
        await receipt.Content.DisposeAsync();
        Assert.True((await Finance(port => port.SavePackageAsync(package.Id,
            package.Package with { Price = 20m, Credits = 500 }, token))).Succeeded);

        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER TR_CreditLedger_FixtureFailure BEFORE INSERT ON CreditLedger FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Fixture failure'", token);
        try
        {
            await Assert.ThrowsAnyAsync<DbUpdateException>(() => Finance(port => port.DecideAsync(purchaseId, true, "Verified", token)));
        }
        finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER TR_CreditLedger_FixtureFailure", token); }
        Assert.Equal(PurchaseStatus.Pending, (await Finance(port => port.PurchaseAsync(purchaseId, token)))!.Status);
        Assert.Single((await Finance(port => port.PurchasesAsync(new("fixture", Status: PurchaseStatus.Pending), token)))!.Items);
        Assert.Equal(0, (await Balance(first.Id)).Available);
        var approved = await Task.WhenAll(Finance(port => port.DecideAsync(purchaseId, true, "Verified", token)),
            Finance(port => port.DecideAsync(purchaseId, true, "Verified", token)));
        Assert.All(approved, value => Assert.True(value.Succeeded, value.Error));
        Assert.Equal(200, (await Balance(first.Id)).Available);
        var order = await Finance(port => port.PurchaseAsync(purchaseId, token));
        Assert.Equal(12.3456m, order!.Package.Package.Price);
        Assert.Equal(190, order.Package.Package.Credits);
        var currentPackage = Assert.Single(await Merchant(port => port.PackagesAsync(first.Id, token)));
        Assert.Equal("Billing.ReferenceUsed", (await Merchant(port => port.RequestAsync(first.Id, purchaseInput with
        {
            Request = Guid.NewGuid(), PackageVersion = currentPackage.Package.Version, PaymentReference = "FIXTURE771"
        }, null, token))).Error);
        var reject = await Merchant(port => port.RequestAsync(first.Id, purchaseInput with
        {
            Request = Guid.NewGuid(), PackageVersion = currentPackage.Package.Version, PaymentReference = "fixture-reject"
        }, null, token));
        Assert.True(reject.Succeeded, reject.Error);
        Assert.True((await Finance(port => port.DecideAsync(reject.Id!.Value, false, "Payment could not be verified", token))).Succeeded);
        Assert.Equal(PurchaseStatus.Rejected, (await Finance(port => port.PurchaseAsync(reject.Id!.Value, token)))!.Status);
        Assert.Equal(200, (await Balance(first.Id)).Available);

        async Task<long> CreateProject(long workspace)
        {
            var store = new Store(workspace, Guid.NewGuid(), "Fixture store", clock.Utc);
            db.Stores.Add(store);
            await db.SaveChangesAsync(token);
            var project = new Project(workspace, store.Id, owner.Id, Guid.NewGuid(), "Fixture catalog", null, store.Profile, clock.Utc);
            project.SetPreferences(Enhancement.RemoveBackground, store.Profile);
            project.Confirm(clock.Utc);
            db.Add(project);
            await db.SaveChangesAsync(token);
            var upload = new CatalogUpload { AccountId = workspace, ProjectId = project.Id, Operation = Guid.NewGuid(),
                Name = "fixture.zip", Kind = UploadKind.Archive, State = UploadState.Available };
            db.Add(upload);
            await db.SaveChangesAsync(token);
            for (var index = 0; index < 4; index++)
            {
                var product = new CatalogProduct { AccountId = workspace, ProjectId = project.Id, Name = $"Product {index}" };
                db.Add(product);
                await db.SaveChangesAsync(token);
                for (var photo = 0; photo < 4; photo++)
                    db.Add(new CatalogImage { AccountId = workspace, ProjectId = project.Id, UploadId = upload.Id, ProductId = product.Id,
                        Name = $"{index}-{photo}.png", MediaType = "image/png", Match = MatchState.Manual, Order = photo });
            }
            await db.SaveChangesAsync(token);
            return project.Id;
        }

        var p1 = await CreateProject(first.Id);
        var p2 = await CreateProject(first.Id);
        var p3 = await CreateProject(second.Id);
        var noTrial = new QuoteRequest([], false, false, 1, false, [BillingService.BackgroundRemoval]);
        Assert.Equal("Billing.MissingPrice", (await Merchant(port => port.EstimateAsync(first.Id, p1, noTrial, token))).Error);
        Assert.Equal("Billing.ProjectUnavailable", (await Merchant(port => port.EstimateAsync(first.Id, p3, noTrial, token))).Error);
        var rate = new RateInput("إزالة الخلفية", "Background removal", PriceUnit.Image, 10, 0.125m, "EGP", true, true,
            clock.Utc.AddMinutes(-1), 1);
        Assert.True((await Staff(port => port.SaveRateAsync(BillingService.BackgroundRemoval, rate, token))).Succeeded);
        async Task<QuoteView> Accept(long workspace, long project, QuoteRequest selection)
        {
            var estimate = await Merchant(port => port.EstimateAsync(workspace, project, selection, token));
            Assert.Null(estimate.Error);
            Assert.True((await Merchant(port => port.AcceptAsync(workspace, project, estimate.Quote!.Reference, token))).Succeeded);
            return estimate.Quote!;
        }

        var outdated = (await Merchant(port => port.EstimateAsync(first.Id, p1, noTrial, token))).Quote!;
        var changed = await db.Set<Project>().SingleAsync(row => row.Id == p1, token);
        changed.Touch(clock.Utc.AddSeconds(1));
        await db.SaveChangesAsync(token);
        Assert.Equal("Billing.QuoteChanged", (await Merchant(port => port.AcceptAsync(first.Id, p1, outdated.Reference, token))).Error);
        var expired = (await Merchant(port => port.EstimateAsync(first.Id, p1, noTrial, token))).Quote!;
        await db.Set<QuoteRecord>().Where(row => row.Reference == expired.Reference).ExecuteUpdateAsync(
            setters => setters.SetProperty(row => row.ExpiresUtc, clock.Utc.AddMinutes(-1)), token);
        Assert.Equal("Billing.QuoteExpired", (await Merchant(port => port.AcceptAsync(first.Id, p1, expired.Reference, token))).Error);
        Assert.True((await Staff(port => port.SaveRateAsync(BillingService.ImageEnhancement,
            rate with { Credits = 0, Trial = false, ExpectedVersion = 1 }, token))).Succeeded);
        var free = await Merchant(port => port.EstimateAsync(first.Id, p1,
            noTrial with { Services = [BillingService.ImageEnhancement] }, token));
        Assert.Null(free.Error);
        Assert.Equal(0, free.Quote!.Required);

        var quote1 = await Accept(first.Id, p1, noTrial);
        var quote2 = await Accept(first.Id, p2, noTrial);
        Assert.Equal(160, quote1.Required);
        Assert.True((await Staff(port => port.SaveRateAsync(BillingService.BackgroundRemoval,
            rate with { Credits = 20, ExpectedVersion = 2 }, token))).Succeeded);
        Assert.Equal(10, Assert.Single((await Merchant(port => port.ReadQuoteAsync(first.Id, p1, quote1.Reference, token))).Quote!.Lines).UnitCredits);

        var operation1 = Guid.NewGuid();
        var operation2 = Guid.NewGuid();
        var reservations = await Task.WhenAll(Worker(port => port.ReserveAsync(first.Id, quote1.Reference, operation1, token)),
            Worker(port => port.ReserveAsync(first.Id, quote2.Reference, operation2, token)));
        var winner = reservations[0].Succeeded ? (quote1, operation1) : (quote2, operation2);
        Assert.Single(reservations, result => result.Succeeded);
        Assert.Single(reservations, result => result.Error == "Billing.Insufficient");
        Assert.Equal(160, (await Balance(first.Id)).Reserved);
        Assert.True((await Worker(port => port.ReserveAsync(first.Id, winner.Item1.Reference, winner.Item2, token))).Succeeded);
        Assert.True((await Worker(port => port.StartAsync(first.Id, winner.Item2, token))).Succeeded);
        Assert.Equal("Billing.AlreadyStarted", (await Worker(port => port.StartAsync(first.Id, winner.Item2, token))).Error);
        Assert.Equal("Billing.AmountInvalid", (await Worker(port => port.SettleAsync(first.Id, winner.Item2, 161, [], token))).Error);
        Assert.True((await Worker(port => port.SettleAsync(first.Id, winner.Item2, 100, [], token))).Succeeded);
        Assert.True((await Worker(port => port.SettleAsync(first.Id, winner.Item2, 100, [], token))).Succeeded);
        Assert.Equal("Billing.Conflict", (await Worker(port => port.SettleAsync(first.Id, winner.Item2, 99, [], token))).Error);
        var refunds = await Task.WhenAll(Worker(port => port.RefundAsync(first.Id, winner.Item2, 20, "Synthetic technical correction", token)),
            Worker(port => port.RefundAsync(first.Id, winner.Item2, 20, "Synthetic technical correction", token)));
        Assert.Equal(refunds[0].Reference, refunds[1].Reference);
        Assert.NotNull(refunds[0].Reference);
        Assert.Equal("Billing.Conflict", (await Worker(port => port.RefundAsync(first.Id, winner.Item2, 10, "Different refund", token))).Error);
        var balance = await Balance(first.Id);
        Assert.Equal(new WalletTotals(120, 0, 190, 100, 10, 20), balance);
        Assert.Equal(100, Assert.Single((await Merchant(port => port.ConsumptionAsync(first.Id, new(), token)))!.Items).Credits);
        Assert.Equal(0, (await Balance(second.Id)).Available);

        var adjustment = Guid.NewGuid();
        foreach (var workspace in new[] { first.Id, second.Id })
            Assert.True((await Staff(port => port.AdjustAsync(workspace, CreditKind.ManualTopUp, 400,
                "Synthetic working credits", adjustment, token))).Succeeded);
        var trial1 = await Accept(first.Id, p1, noTrial with { UseTrial = true });
        var trial2 = await Accept(second.Id, p3, noTrial with { UseTrial = true });
        Assert.Equal(180, Assert.Single(trial1.Lines).TrialDeduction);
        var trialOperation = Guid.NewGuid();
        Assert.True((await Worker(port => port.ReserveAsync(first.Id, trial1.Reference, trialOperation, token))).Succeeded);
        Assert.Equal("Billing.TrialChanged", (await Worker(port => port.ReserveAsync(second.Id, trial2.Reference, Guid.NewGuid(), token))).Error);
        db.ChangeTracker.Clear();
        await db.Set<ReservationRecord>().Where(row => row.Operation == trialOperation).ExecuteUpdateAsync(
            setters => setters.SetProperty(row => row.ExpiresUtc, clock.Utc.AddMinutes(-1)), token);
        Assert.Equal(1, await Worker(port => port.ReleaseAbandonedAsync(token)));
        Assert.Equal(0, (await Merchant(port => port.WalletAsync(first.Id, token)))!.Trial.ReservedProducts);

        var secondTrialOperation = Guid.NewGuid();
        Assert.True((await Worker(port => port.ReserveAsync(second.Id, trial2.Reference, secondTrialOperation, token))).Succeeded);
        Assert.True((await Worker(port => port.StartAsync(second.Id, secondTrialOperation, token))).Succeeded);
        var targets = (await Worker(port => port.ReadAsync(second.Id, secondTrialOperation, token)))!.TrialTargets;
        Assert.Equal(9, targets.Count(row => row.Image.HasValue));
        Assert.Equal(3, targets.Count(row => !row.Image.HasValue));
        Assert.True((await Worker(port => port.SettleAsync(second.Id, secondTrialOperation, 40, targets, token))).Succeeded);
        var usage = (await Merchant(port => port.WalletAsync(first.Id, token)))!.Trial;
        Assert.Equal(new TrialUsage(true, 0, 3, 0, 9), usage);
        var exhausted = await Merchant(port => port.EstimateAsync(first.Id, p2, noTrial with { UseTrial = true }, token));
        Assert.Equal(0, Assert.Single(exhausted.Quote!.Lines).TrialDeduction);
        Assert.Null(await Worker(port => port.ReadAsync(first.Id, secondTrialOperation, token)));
        var history = await Merchant(port => port.HistoryAsync(first.Id, new(Oldest: true), token));
        Assert.NotNull(history);
        Assert.Single(history.Items, item => item.Kind == CreditKind.Purchase);
        Assert.Single(history.Items, item => item.Kind == CreditKind.Refund);
        Assert.Equal((await Balance(first.Id)).Available, history.Items[^1].After);
        foreach (var pair in history.Items.Zip(history.Items.Skip(1)))
        {
            Assert.Equal(pair.First.After, pair.Second.Before);
            Assert.Equal(pair.First.ReservedAfter, pair.Second.ReservedBefore);
        }
        await TestDatabase.AssertServerErrorAsync(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE CreditLedger SET Amount = 999 WHERE AccountId = {first.Id}", token), 1644);
        await TestDatabase.AssertServerErrorAsync(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM CreditLedger WHERE AccountId = {first.Id}", token), 1644);
    }

    private static MemoryStream Receipt()
    {
        using var image = new SKBitmap(4, 4);
        image.Erase(SKColors.Blue);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return new(data.ToArray());
    }

    private sealed class FixtureClock(DateTimeOffset now) : TimeProvider
    {
        public DateTime Utc => now.UtcDateTime;
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixtureEmail : IEmailService
    {
        public bool IsAvailable => false;
        public Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Financial fixture must not send email.");
    }

    private sealed class FixtureStorage : IFileStorage
    {
        private readonly ConcurrentDictionary<string, byte[]> files = new();
        public async Task PutAsync(string key, Stream source, CancellationToken cancellationToken)
        {
            using var stream = new MemoryStream();
            await source.CopyToAsync(stream, cancellationToken);
            files[key] = stream.ToArray();
        }
        public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(files.TryGetValue(key, out var content) ? new MemoryStream(content, writable: false) : null);
        public Task DeleteAsync(string key, CancellationToken cancellationToken)
        {
            files.TryRemove(key, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class FixtureAuthentication : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(
            AuthenticateResult.Success(new AuthenticationTicket(context.User,
                new AuthenticationProperties(new Dictionary<string, string?> { [IdentitySessionEvents.SecretKey] =
                    context.User.FindFirstValue("fixture-session") }), scheme ?? IdentityConstants.ApplicationScheme)));
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }
}
