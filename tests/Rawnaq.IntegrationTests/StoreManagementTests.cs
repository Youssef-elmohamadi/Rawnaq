using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Storage;
using Rawnaq.Application.Stores;
using Rawnaq.Domain.Accounts;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Infrastructure.Stores;
using SkiaSharp;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class StoreManagementTests
{
    [Fact]
    public async Task Logo_decoding_enforces_format_dimensions_and_size()
    {
        var token = TestContext.Current.CancellationToken;
        await using var svg = new MemoryStream("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray());
        Assert.Equal("Store.LogoFormat", (await StoreLogo.ReadAsync(svg, token)).Error);
        await using var tooLarge = new MemoryStream(new byte[StoreValidation.MaxLogoBytes + 1]);
        Assert.Equal("Store.LogoSize", (await StoreLogo.ReadAsync(tooLarge, token)).Error);
        await using var tooWide = EncodeLogo(SKEncodedImageFormat.Png, 2049);
        Assert.Equal("Store.LogoDimensions", (await StoreLogo.ReadAsync(tooWide, token)).Error);

        foreach (var format in new[] { SKEncodedImageFormat.Png, SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Webp })
        {
            await using var input = EncodeLogo(format);
            var (image, error) = await StoreLogo.ReadAsync(input, token);
            await using var output = Assert.IsType<MemoryStream>(image);
            Assert.Null(error);
            using var codec = SKCodec.Create(output);
            Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        }
    }

    [Fact]
    public void Validates_optional_metadata_and_authoritative_limits()
    {
        var profile = new StoreProfile("#blue", "#2563eb", new string('a', 401), (ContentLanguage)99, null, null);
        var input = new StoreInput("  ", "file:///private", (StorePlatform)99, null, null, profile);
        var errors = StoreValidation.Validate(input, true);
        Assert.Equal(6, errors.Count);
        Assert.False(StoreValidation.Validate(input, false).ContainsKey("Platform"));
        Assert.Empty(StoreValidation.Validate(new("Store", null, null, null, null, new(null, null, null, null, null, null)), true));
    }

    [Fact]
    public async Task Persists_and_enforces_access_on_the_isolated_database()
    {
        var ddl = RegistrationDatabaseTests.ReadConnection("RAWNAQ_IDENTITY_MIGRATION_MYSQL");
        var runtime = RegistrationDatabaseTests.ReadConnection("RAWNAQ_IDENTITY_TEST_MYSQL");
        Assert.NotEqual(ddl.UserID, runtime.UserID);
        var token = TestContext.Current.CancellationToken;
        await using var admin = new RawnaqDbContext(TestDatabase.Options(ddl.ConnectionString));
        Assert.False(admin.Database.HasPendingModelChanges());
        await admin.Database.MigrateAsync("20261208205720_SecurityAuditHardening", token);
        var accountsBefore = await admin.Accounts.CountAsync(token);
        var first = new Account();
        first.Rename("Workspace one");
        var second = new Account();
        second.Rename("Workspace two");
        admin.Accounts.AddRange(first, second);
        await admin.SaveChangesAsync(token);
        await admin.Database.MigrateAsync(token);
        Assert.Equal(accountsBefore + 2, await admin.Accounts.CountAsync(token));

        var storage = new Files();
        var registration = new ServiceCollection();
        registration.AddLogging().AddDataProtection();
        registration.AddSingleton<IConfiguration>(TestDatabase.Configuration);
        registration.AddSingleton<IFileStorage>(storage);
        registration.AddInfrastructure(runtime.ConnectionString);
        registration.AddScoped<IAuthenticationService, TestAuthentication>();
        await using var provider = registration.BuildServiceProvider();
        await using var primary = provider.CreateAsyncScope();
        var userManager = primary.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();

        async Task<ClaimsPrincipal> Actor(MerchantRole role, long account)
        {
            var email = Guid.NewGuid().ToString("N") + "@example.invalid";
            var user = new RawnaqUser { Kind = UserKind.Merchant, Email = email, UserName = email, EmailConfirmed = true };
            Assert.True((await userManager.CreateAsync(user)).Succeeded);
            var secret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            var now = DateTime.UtcNow;
            admin.MerchantMemberships.Add(new MerchantMembership { AccountId = account, UserId = user.Id, Role = role, JoinedAtUtc = now });
            admin.AccountSessions.Add(new AccountSession { Id = Guid.NewGuid(), UserId = user.Id,
                SecretHash = IdentitySessionEvents.SecretHash(new AuthenticationProperties(new Dictionary<string, string?> { [IdentitySessionEvents.SecretKey] = secret }))!,
                CreatedAtUtc = now, LastActiveAtUtc = now, ExpiresAtUtc = now.AddHours(1), Device = "Other", Browser = "Other" });
            await admin.SaveChangesAsync(token);
            return new(new ClaimsIdentity(new[] {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(IdentityAccess.MerchantClaim, "true"),
                new Claim(userManager.Options.ClaimsIdentity.SecurityStampClaimType, user.SecurityStamp!),
                new Claim("test-session", secret) }, "StoreTest"));
        }

        var owner = await Actor(MerchantRole.Owner, first.Id);
        var editor = await Actor(MerchantRole.Editor, first.Id);
        var manager = await Actor(MerchantRole.Manager, first.Id);
        var viewer = await Actor(MerchantRole.Viewer, first.Id);
        var reviewer = await Actor(MerchantRole.Reviewer, first.Id);
        var outsider = await Actor(MerchantRole.Owner, second.Id);
        var input = new StoreInput("Example shop", "https://example.invalid", StorePlatform.Salla, "Fashion", "Description",
            new("#2563eb", null, null, ContentLanguage.Both, WritingTone.Friendly, "Keep it concise."));

        async Task<T> As<T>(ClaimsPrincipal actor, Func<IStores, Task<T>> action)
        {
            await using var scope = provider.CreateAsyncScope();
            var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            http.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = actor };
            try { return await action(scope.ServiceProvider.GetRequiredService<IStores>()); }
            finally { http.HttpContext = null; }
        }

        var key = Guid.NewGuid();
        await using var logo = EncodeLogo(SKEncodedImageFormat.Png);
        var created = await As(owner, x => x.SaveAsync(first.Id, null, key, input, logo, false, token));
        Assert.Equal(StoreOutcome.Saved, created.Outcome);
        var store = created.Id!.Value;
        Assert.Equal(store, (await As(owner, x => x.SaveAsync(first.Id, null, key, input, null, false, token))).Id);
        Assert.Single(storage.Objects);
        Assert.Equal(accountsBefore + 2, await admin.Accounts.CountAsync(token));
        var unchanged = (await As(viewer, x => x.ReadAsync(first.Id, store, token)))!;
        Assert.Equal("#2563EB", unchanged.Store.Profile.PrimaryColor);
        await using var availableLogo = await As(viewer, x => x.OpenLogoAsync(first.Id, store, token));
        Assert.NotNull(availableLogo);
        Assert.NotNull(await As(reviewer, x => x.ReadAsync(first.Id, store, token)));
        Assert.Null(await As(outsider, x => x.ReadAsync(first.Id, store, token)));
        Assert.Null(await As(outsider, x => x.OpenLogoAsync(first.Id, store, token)));
        Assert.Null(await As(outsider, x => x.ReadAsync(second.Id, store, token)));
        Assert.Null(await As(outsider, x => x.ListAsync(first.Id, new(null, null, StoreStatus.All, StoreSort.Name, 1), token)));

        var originalVersion = unchanged.Store.Summary.Version;
        Assert.Equal(StoreOutcome.Forbidden, (await As(viewer, x => x.SaveAsync(first.Id, store, originalVersion, input, null, false, token))).Outcome);
        Assert.Equal(StoreOutcome.Forbidden, (await As(editor, x => x.SaveAsync(first.Id, null, Guid.NewGuid(), input, null, false, token))).Outcome);
        await using var replacement = EncodeLogo(SKEncodedImageFormat.Jpeg);
        var edited = input with { Name = "Unprivileged rename", Profile = input.Profile with { Tone = WritingTone.Luxury } };
        Assert.Equal(StoreOutcome.Saved, (await As(editor, x => x.SaveAsync(first.Id, store, originalVersion, edited, replacement, false, token))).Outcome);
        Assert.Single(storage.Objects);
        var current = (await As(owner, x => x.ReadAsync(first.Id, store, token)))!;
        Assert.Equal(input.Name, current.Store.Summary.Name);
        Assert.Equal(WritingTone.Luxury, current.Store.Profile.Tone);
        Assert.Equal(StoreOutcome.Conflict, (await As(manager, x => x.SaveAsync(first.Id, store, originalVersion, input, null, false, token))).Outcome);
        Assert.Equal(StoreOutcome.Forbidden, (await As(editor, x => x.ArchiveAsync(first.Id, store, current.Store.Summary.Version, true, token))).Outcome);
        Assert.Equal(StoreOutcome.Saved, (await As(manager, x => x.ArchiveAsync(first.Id, store, current.Store.Summary.Version, true, token))).Outcome);
        var archived = (await As(owner, x => x.ListAsync(first.Id, new("Fashion", StorePlatform.Salla, StoreStatus.Archived, StoreSort.Name, 1), token)))!;
        var archivedRow = Assert.Single(archived.Stores);
        Assert.True(archivedRow.Archived);
        Assert.Equal(StoreOutcome.Saved, (await As(owner, x => x.ArchiveAsync(first.Id, store, archivedRow.Version, false, token))).Outcome);
        var restored = (await As(owner, x => x.ReadAsync(first.Id, store, token)))!;
        Assert.Equal(StoreOutcome.Saved, (await As(manager, x => x.SaveAsync(first.Id, store, restored.Store.Summary.Version, input, null, true, token))).Outcome);
        Assert.Empty(storage.Objects);

        for (var i = 0; i < 12; i++)
            Assert.Equal(StoreOutcome.Saved, (await As(manager, x => x.SaveAsync(first.Id, null, Guid.NewGuid(),
                input with { Name = "Sample " + i.ToString("D2") }, null, false, token))).Outcome);
        var page = (await As(viewer, x => x.ListAsync(first.Id, new(null, null, StoreStatus.Active, StoreSort.Name, 2), token)))!;
        Assert.Equal(2, page.TotalPages);
        Assert.Single(page.Stores);
        Assert.Contains(await admin.AuditLog.AsNoTracking().ToListAsync(token), row => row.EntityType == "Store" && row.Action == "StoreArchived");
        admin.AccountDeletionRequests.Add(new AccountDeletionRequest { Target = AccountSettings.TenantTarget(first.Id),
            RequestedBy = long.Parse(owner.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture),
            RequestedAtUtc = DateTime.UtcNow, ExecuteAfterUtc = DateTime.UtcNow.AddDays(14) });
        await admin.SaveChangesAsync(token);
        Assert.False((await As(manager, x => x.AccessAsync(first.Id, token)))!.Manage);
        Assert.Equal(StoreOutcome.Forbidden, (await As(manager, x => x.SaveAsync(first.Id, null, Guid.NewGuid(), input, null, false, token))).Outcome);
    }

    private static MemoryStream EncodeLogo(SKEncodedImageFormat format, int width = 10)
    {
        using var bitmap = new SKBitmap(width, 10);
        bitmap.Erase(SKColors.Blue);
        using var data = bitmap.Encode(format, 90);
        return new MemoryStream(data.ToArray());
    }

    private sealed class TestAuthentication : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(context.User,
                new AuthenticationProperties(new Dictionary<string, string?> { [IdentitySessionEvents.SecretKey] = context.User.FindFirstValue("test-session") }), scheme!)));
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }

    private sealed class Files : IFileStorage
    {
        internal Dictionary<string, byte[]> Objects { get; } = [];
        public async Task PutAsync(string key, Stream source, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await source.CopyToAsync(copy, cancellationToken);
            Objects.Add(key, copy.ToArray());
        }
        public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(Objects.TryGetValue(key, out var data) ? new MemoryStream(data) : null);
        public Task DeleteAsync(string key, CancellationToken cancellationToken)
        {
            Objects.Remove(key);
            return Task.CompletedTask;
        }
    }
}
