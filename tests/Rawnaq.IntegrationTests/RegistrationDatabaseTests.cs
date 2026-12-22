using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MySql.Data.MySqlClient;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class RegistrationDatabaseTests
{
    internal const string MigrationVariable = "RAWNAQ_IDENTITY_MIGRATION_MYSQL";
    internal const string RuntimeVariable = "RAWNAQ_IDENTITY_TEST_MYSQL";
    internal static uint IsolatedPort => Environment.GetEnvironmentVariable("RAWNAQ_IDENTITY_TEST_PORT") switch
    {
        null or "" or "3307" => 3307,
        { } value when uint.TryParse(value, out var port) && port is >= 49152 and <= 65535 => port,
        _ => throw new InvalidOperationException("An alternate isolated test port must be in the private port range.")
    };
    private static readonly Uri ConfirmPage = new("https://localhost/Account/Confirm");

    public static bool HasIsolatedConnections =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MigrationVariable)) &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RuntimeVariable));

    [Fact(Skip = "Separate migration and runtime credentials for rawnaq_identity_test are required.",
        SkipUnless = nameof(HasIsolatedConnections))]
    public async Task RegistrationIsAtomicAndConfirmationAndResendAreBounded()
    {
        var migration = ReadConnection(MigrationVariable);
        var runtime = ReadConnection(RuntimeVariable);
        Assert.NotEqual(migration.UserID, runtime.UserID);
        var cancellation = TestContext.Current.CancellationToken;
        await using var admin = new RawnaqDbContext(TestDatabase.Options(migration.ConnectionString));
        var initial = admin.Database.GetMigrations().Single(name => name.EndsWith("_InitialIdentity", StringComparison.Ordinal));
        var registrationMigration = admin.Database.GetMigrations()
            .Single(name => name.EndsWith("_RegistrationAndEmailVerification", StringComparison.Ordinal));
        var migrator = admin.GetService<IMigrator>();
        await migrator.MigrateAsync(registrationMigration, cancellation);
        Assert.Equal(2, (await admin.Database.GetAppliedMigrationsAsync(cancellation)).Count());
        await migrator.MigrateAsync(initial, cancellation);
        Assert.Single(await admin.Database.GetAppliedMigrationsAsync(cancellation));
        await migrator.MigrateAsync(registrationMigration, cancellation);
        Assert.Equal(2, (await admin.Database.GetAppliedMigrationsAsync(cancellation)).Count());

        await migrator.MigrateAsync(cancellationToken: cancellation);
        var clock = new RegistrationClock();
        var mailbox = new Mailbox();
        var fail = new FailingConsent();
        var services = new ServiceCollection();
        services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(TestDatabase.Configuration);
        services.AddLogging().AddDataProtection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IEmailService>(mailbox);
        services.AddInfrastructure(runtime.ConnectionString);
        services.ConfigureDbContext<RawnaqDbContext>(options => options.AddInterceptors(fail));
        await using var provider = services.BuildServiceProvider();

        var address = $"{Guid.NewGuid():N}@example.invalid";
        var request = new MerchantRegistration("Test merchant", address, "a long example passphrase", "en", "test-1", "test-2");
        var accountsBefore = await admin.Accounts.CountAsync(cancellation);

        async Task<RegistrationOutcome> Register(MerchantRegistration input)
        {
            await using var scope = provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IRegistration>().RegisterAsync(input, ConfirmPage, cancellation);
        }

        Assert.Equal(RegistrationOutcome.InvalidName, await Register(request with { Name = " " }));
        Assert.Equal(RegistrationOutcome.InvalidEmail, await Register(request with { Email = "invalid" }));
        Assert.Equal(RegistrationOutcome.InvalidPassword, await Register(request with { Password = "short" }));
        fail.Enabled = true;
        var failedAddress = $"{Guid.NewGuid():N}@example.invalid";
        await Assert.ThrowsAsync<InvalidOperationException>(() => Register(request with { Email = failedAddress }));
        fail.Enabled = false;
        Assert.Equal(accountsBefore, await admin.Accounts.CountAsync(cancellation));
        Assert.False(await admin.Users.AnyAsync(user => user.Email == failedAddress, cancellation));
        Assert.Empty(mailbox.Messages);

        var outcomes = await Task.WhenAll(Register(request), Register(request with { Email = address.ToUpperInvariant() }));
        Assert.All(outcomes, outcome => Assert.Equal(RegistrationOutcome.Accepted, outcome));
        Assert.Equal(accountsBefore + 1, await admin.Accounts.CountAsync(cancellation));
        var merchant = await admin.Users.AsNoTracking().SingleAsync(user => user.NormalizedEmail == address.ToUpperInvariant(), cancellation);
        Assert.Equal(UserKind.Merchant, merchant.Kind);
        Assert.Equal(1, await admin.Database.SqlQuery<long>(
            $"SELECT COUNT(*) AS Value FROM MerchantMemberships WHERE UserId={merchant.Id} AND Role=1").SingleAsync(cancellation));
        Assert.False(merchant.EmailConfirmed);
        async Task Dispatch()
        {
            await using var worker = provider.CreateAsyncScope();
            await worker.ServiceProvider.GetRequiredService<Rawnaq.Infrastructure.Accounts.AccountEmailDispatcher>()
                .DispatchAsync(cancellation);
        }
        Assert.Empty(mailbox.Messages);
        await Dispatch();
        var original = Assert.Single(mailbox.Messages);
        await using var scope = provider.CreateAsyncScope();
        var registration = scope.ServiceProvider.GetRequiredService<IRegistration>();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<RawnaqUser>>();
        Assert.False((await signIn.CheckPasswordSignInAsync(merchant, request.Password, true)).Succeeded);

        await registration.ResendAsync(address, ConfirmPage, cancellation);

        await Dispatch();
        Assert.Single(mailbox.Messages);
        for (var i = 1; i <= 4; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(1));
            await registration.ResendAsync(address, ConfirmPage, cancellation);
            await Dispatch();
        }
        clock.Advance(TimeSpan.FromMinutes(1));
        await registration.ResendAsync(address, ConfirmPage, cancellation);
        await Dispatch();
        await registration.ResendAsync("unknown@example.invalid", ConfirmPage, cancellation);
        await Dispatch();
        Assert.Equal(5, mailbox.Messages.Count);

        // Reject a delivery failure without undoing registration. A later eligible resend can deliver.
        mailbox.Available = false;
        clock.Advance(TimeSpan.FromHours(1));
        await registration.ResendAsync(address, ConfirmPage, cancellation);
        await Dispatch();
        Assert.Equal(5, mailbox.Messages.Count);
        mailbox.Available = true;
        clock.Advance(TimeSpan.FromMinutes(1));
        await registration.ResendAsync(address, ConfirmPage, cancellation);
        await Dispatch();
        Assert.Equal(6, mailbox.Messages.Count);

        var token = original.ConfirmationLink!.Fragment[1..].Split('.', 2)[1];
        var options = provider.GetRequiredService<IOptions<EmailConfirmationOptions>>().Value;
        Assert.Equal(TimeSpan.FromHours(24), options.TokenLifespan);
        options.TokenLifespan = TimeSpan.Zero;
        Assert.False(await registration.ConfirmAsync(merchant.Id, token, cancellation));
        options.TokenLifespan = TimeSpan.FromHours(24);
        Assert.False(await registration.ConfirmAsync(merchant.Id, "A" + token, cancellation));
        Assert.True(await registration.ConfirmAsync(merchant.Id, token, cancellation));
        Assert.False(await registration.ConfirmAsync(merchant.Id, token, cancellation));
        Assert.Equal(RegistrationOutcome.Accepted, await Register(request));
        await registration.ResendAsync(address, ConfirmPage, cancellation);
        await Dispatch();
        Assert.Equal(6, mailbox.Messages.Count);
        Assert.Equal(accountsBefore + 1, await admin.Accounts.CountAsync(cancellation));
    }

    internal static MySqlConnectionStringBuilder ReadConnection(string variable)
    {
        var target = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(variable));
        if (target.Server != "127.0.0.1" || target.Port != IsolatedPort || target.Database != "rawnaq_identity_test" ||
            string.IsNullOrWhiteSpace(target.UserID) || target.UserID.Equals("root", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only rawnaq_identity_test with dedicated credentials is permitted.");
        return target;
    }

    private sealed class Mailbox : IEmailService
    {
        public bool IsAvailable => true;
        public bool Available { get; set; } = true;
        public System.Collections.Concurrent.ConcurrentQueue<VerificationEmail> Messages { get; } = new();

        public Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken)
        {
            if (Available)
                Messages.Enqueue(message);
            return Task.FromResult(Available);
        }
    }

    private sealed class RegistrationClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan elapsed) => now += elapsed;
    }

    private sealed class FailingConsent : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context!.ChangeTracker.Entries().Any(entry =>
                entry.Metadata.ClrType.Name == "RegistrationConsent" && entry.State == EntityState.Added))
                throw new InvalidOperationException("Synthetic consent persistence failure.");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
