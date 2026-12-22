using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Application.Projects;
using Rawnaq.Application.Stores;
using Rawnaq.Domain.Accounts;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using static RawnaqQA.Launcher;

namespace RawnaqQA;

internal sealed class Mailbox(PrivatePickup pickup) : IEmailService
{
    private readonly ConcurrentDictionary<string, VerificationEmail> latest = new(StringComparer.OrdinalIgnoreCase);
    public Uri? Origin { get; set; }
    public bool IsAvailable => true;
    public Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken)
    {
        if (message.ConfirmationLink is { } link)
        {
            Require(link.Scheme == "https" && link.Authority == Origin?.Authority && link.UserInfo.Length == 0);
            pickup.Save("Mail", message.Address, link.AbsoluteUri);
        }
        pickup.Save("Delivery", message.Address, $"{DateTimeOffset.UtcNow:O} {message.Kind} ({message.Locale})");
        if (message.VerificationCode is not null) latest[message.Address] = message;
        return Task.FromResult(true);
    }

    public string? TakeCode(string address) => latest.TryRemove(address, out var item) ? item.VerificationCode : null;

    public async Task<string> TakeLinkAsync(string address, Uri expected)
    {
        for (var i = 0; i < 100; i++)
        {
            try
            {
                var link = new Uri(pickup.Read("Mail", address));
                if (link.GetLeftPart(UriPartial.Path) == expected.GetLeftPart(UriPartial.Path))
                    return link.Fragment[1..];
            }
            catch (FileNotFoundException) when (i < 99) { /* The outbox worker has not published it yet. */ }
            await Task.Delay(250);
        }
        throw new TimeoutException();
    }
}

internal sealed partial class Scenario(IServiceProvider services, Uri origin, X509Certificate2 certificate, Mailbox mail, PrivatePickup pickup,
    bool verifyAdmin, string? fixtures)
{
    private const string First = "atlas@example.invalid";
    private const string Second = "lotus@example.invalid";
    private const string Staff = "staff@example.invalid";
    private const string Finance = "finance@example.invalid";
    private static readonly MerchantRole[] TeamRoles = [MerchantRole.Manager, MerchantRole.Editor, MerchantRole.Reviewer, MerchantRole.Viewer];

    private HttpClient Client(CookieContainer cookies) => new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false, CookieContainer = cookies,
        ServerCertificateCustomValidationCallback = (req, cert, _, _) =>
            req.RequestUri?.Authority == origin.Authority && certificate.Equals(cert)
    }) { BaseAddress = origin, Timeout = TimeSpan.FromSeconds(30) };

    public async Task CheckHealthAsync()
    {
        Stage = "runtime readiness";
        using var client = Client(new());
        using var result = await client.GetAsync("/health/ready");
        Require(result.StatusCode == HttpStatusCode.OK && await result.Content.ReadAsStringAsync() == "Healthy");
        Stage = "local dashboard assets";
        foreach (var path in new[] { "/generated/site.css", "/generated/alpine.js", "/css/dashboard.css", "/js/dashboard.js" })
        {
            using var asset = await client.GetAsync(path);
            Require(asset.StatusCode == HttpStatusCode.OK && asset.Content.Headers.ContentLength > 0);
        }
    }

    public async Task SeedAsync()
    {
        var firstPassword = Password(First);
        var secondPassword = Password(Second);
        var staffPassword = Password(Staff);
        if (fixtures != null) Pass5Files.Create(fixtures);
        await RegisterAsync("Atlas", First, firstPassword);
        await RegisterAsync("Lotus", Second, secondPassword);
        var invitation = new Uri(origin, "/Account/AcceptTeamInvitation");
        long firstId = 0;
        long secondId = 0;
        await AsMerchantAsync(First, firstPassword, async provider =>
        {
            firstId = await WorkspaceAsync(provider, "Atlas");
            if (fixtures != null) await PreparePaidAsync(provider, firstId);
            Stage = "Viewer invitation";
            Require(await provider.GetRequiredService<IMerchantTeam>().InviteAsync(firstId, Second,
                MerchantRole.Viewer, invitation, "en", default) == MerchantTeamResult.Success);
            foreach (var role in TeamRoles)
                Require(await provider.GetRequiredService<IMerchantTeam>().InviteAsync(firstId, Address(role),
                    role, invitation, "en", default) == MerchantTeamResult.Success);
        });
        var token = await mail.TakeLinkAsync(Second, invitation);
        await AsMerchantAsync(Second, secondPassword, async provider =>
        {
            secondId = await WorkspaceAsync(provider, "Lotus");
            if (fixtures != null) await PrepareTrialAsync(provider, secondId);
            Stage = "verified invitation acceptance";
            Require(await provider.GetRequiredService<IMerchantTeam>().AcceptAsync(token, null, default) == MerchantTeamResult.Success);
        });
        await AsMerchantAsync(Second, secondPassword, async provider =>
        {
            Stage = "workspace permissions";
            var team = provider.GetRequiredService<IMerchantTeam>();
            var scopes = await team.ScopesAsync(default);
            Require(scopes.Count == (fixtures == null ? 2 : 3) &&
                (fixtures == null || scopes.Single(s => s.AccountId == other.Workspace).Role == MerchantRole.Owner) &&
                scopes.Single(s => s.AccountId == firstId).Role == MerchantRole.Viewer &&
                scopes.Single(s => s.AccountId == secondId).Role == MerchantRole.Owner &&
                !await team.AllowsAsync(firstId, MerchantPermission.Edit, default));
        });
        foreach (var role in TeamRoles)
        {
            Stage = $"invited merchant {role}";
            var address = Address(role);
            var invitationToken = await mail.TakeLinkAsync(address, invitation);
            var password = Password(address);
            await using var scope = services.CreateAsyncScope();
            var team = scope.ServiceProvider.GetRequiredService<IMerchantTeam>();
            var profile = new MerchantInviteRegistration($"QA {role}", password, "en", "test-terms", "test-privacy");
            Require(await team.AcceptAsync(invitationToken, profile, default) == MerchantTeamResult.Success);
            await AsMerchantAsync(address, password, async provider =>
            {
                Stage = $"merchant scope {role}";
                var access = provider.GetRequiredService<IMerchantTeam>();
                var membership = (await access.ScopesAsync(default)).Single();
                Require(membership.AccountId == firstId && membership.Role == role);
                Require(!await access.AllowsAsync(secondId, MerchantPermission.View, default));
                if (fixtures != null && role == MerchantRole.Editor)
                {
                    Require(await access.AllowsAsync(firstId, MerchantPermission.Edit, default));
                    if (verifyAdmin) await CheckImportsAsync(provider, firstId);
                }
            });
        }
        Console.WriteLine("Six merchants, five roles, private mail and workspace boundaries verified.");
        await ProvisionStaffAsync(staffPassword, firstId, secondId);
        if (fixtures != null) await CheckPass5Async(firstId);
    }

    private static string Address(MerchantRole role) => role.ToString().ToLowerInvariant() + "@example.invalid";

    private async Task RegisterAsync(string name, string address, string password)
    {
        Stage = "merchant registration and local mail";
        await using var scope = services.CreateAsyncScope();
        var registration = scope.ServiceProvider.GetRequiredService<IRegistration>();
        var confirmation = new Uri(origin, "/Account/Confirm");
        Require(await registration.RegisterAsync(new(name, address, password, "en", "test-terms", "test-privacy"),
            confirmation, default) == RegistrationOutcome.Accepted);
        var proof = (await mail.TakeLinkAsync(address, confirmation)).Split('.', 2);
        Require(await registration.ConfirmAsync(long.Parse(proof[0]), proof[1], default));
    }

    private static async Task PostAsync(HttpClient client, string path, Dictionary<string, string> fields, string destination)
    {
        Stage = $"HTTPS {path}";
        var html = await client.GetStringAsync(path);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Require(token.Success);
        fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(token.Groups[1].Value);
        using var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));
        Require(response.StatusCode == HttpStatusCode.Redirect &&
            response.Headers.Location?.OriginalString.Split('?')[0] == destination);
    }

    private async Task AsMerchantAsync(string email, string password, Func<IServiceProvider, Task> action)
    {
        var cookies = new CookieContainer();
        using var client = Client(cookies);
        await PostAsync(client, "/Account/Login", new() { ["Input.Email"] = email, ["Input.Password"] = password }, "/Account/Home");
        using var page = await client.GetAsync("/Account/Scopes");
        Require(page.StatusCode == HttpStatusCode.OK);
        await WithTicketAsync(cookies, action);
    }

    private async Task WithTicketAsync(CookieContainer cookies, Func<IServiceProvider, Task> action, bool signOut = true)
    {
        // Only a real cookie from the normal Razor login can authorize the fixture's application calls.
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var accessor = provider.GetRequiredService<IHttpContextAccessor>();
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Scheme = origin.Scheme;
        context.Request.Host = HostString.FromUriComponent(origin);
        context.Request.Headers.Cookie = cookies.GetCookieHeader(origin);
        accessor.HttpContext = context;
        try
        {
            Stage = "authenticated session";
            var ticket = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            Require(ticket.Succeeded);
            context.User = ticket.Principal!;
            await action(provider);
            if (signOut) await provider.GetRequiredService<IAccountAccess>().SignOutAsync(default);
        }
        finally { accessor.HttpContext = null; }
    }

    private static async Task<long> WorkspaceAsync(IServiceProvider provider, string name)
    {
        Stage = "workspace name";
        var team = provider.GetRequiredService<IMerchantTeam>();
        var workspace = (await team.ScopesAsync(default)).Single(s => s.Role == MerchantRole.Owner).AccountId;
        Require(await provider.GetRequiredService<IAccountSettings>().RenameTenantAsync(workspace, name, default) ==
            AccountSettingResult.Success);
        Stage = "store creation";
        var profile = new StoreProfile(null, null, null, ContentLanguage.Both, WritingTone.Friendly, null);
        var store = await provider.GetRequiredService<IStores>().SaveAsync(workspace, null, Guid.NewGuid(),
            new(name + " Shop", null, StorePlatform.Salla, null, null, profile), null, false, default);
        Require(store.Outcome == StoreOutcome.Saved);
        Stage = "project creation";
        var projects = provider.GetRequiredService<IProjects>();
        var created = await projects.SaveAsync(workspace, null, Guid.NewGuid(), new(store.Id!.Value, name + " Catalog", null), default);
        Require(created.Error is null);
        var id = created.Id!.Value;
        async Task<Guid> Version() => (await projects.ReadAsync(workspace, id, default))!.Version;
        Require((await projects.PreferencesAsync(workspace, id, await Version(), Enhancement.ImproveTitle, profile, default)).Error is null);
        Stage = "local catalog intake";
        using var csv = new MemoryStream(Encoding.UTF8.GetBytes($"SKU,Name,Price\r\n{name}-01,Sample bag,20\r\n{name}-02,Sample hat,15"));
        var uploaded = await projects.UploadAsync(workspace, id, Guid.NewGuid(), "sample.csv", csv, null, default);
        Require(uploaded.Error is null);
        var upload = uploaded.Id!.Value;
        var preview = await projects.PreviewAsync(workspace, id, upload, null, default);
        Require((await projects.MapAsync(workspace, id, upload, await Version(), 0, preview!.Mapping, default)).Error is null);
        Require((await projects.ReviewAsync(workspace, id, null, CatalogFilter.All, 1, default))?.Items.Count == 2);
        return workspace;
    }

    private async Task ProvisionStaffAsync(string password, long atlas, long lotus)
    {
        Stage = "staff bootstrap";
        await using var scope = services.CreateAsyncScope();
        var bootstrap = scope.ServiceProvider.GetRequiredService<IPlatformBootstrap>();
        var result = await bootstrap.ProvisionAsync(new(Staff, "QA supervisor", password, key =>
        {
            pickup.Save("Mfa", Staff, key);
            return Authenticator.TestCode(key);
        }, () => mail.TakeCode(Staff)), default);
        Require(result == PlatformAccessResult.Success);

        // Use the same Identity setup as the dedicated Finance fixture in PlatformAccessBrowserTests.
        Stage = "Finance Identity enrollment";
        var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
        var user = new RawnaqUser { UserName = Finance, Email = Finance, DisplayName = "QA Finance", Kind = UserKind.Staff };
        Require((await users.CreateAsync(user, Password(Finance))).Succeeded);
        Require((await users.ConfirmEmailAsync(user, await users.GenerateEmailConfirmationTokenAsync(user))).Succeeded);
        Require((await users.ResetAuthenticatorKeyAsync(user)).Succeeded);
        pickup.Save("Mfa", Finance, (await users.GetAuthenticatorKeyAsync(user))!);
        Require((await users.SetTwoFactorEnabledAsync(user, true)).Succeeded);
        Require((await users.AddToRoleAsync(user, PlatformAccess.Finance)).Succeeded);

        await NextCodeWindowAsync();
        await AsStaffAsync(Staff, async provider =>
        {
            Stage = "administrator reauthentication";
            var access = provider.GetRequiredService<IPlatformStaffAccess>();
            Require(await access.AllowsAsync(PlatformAccess.ManageStaff, default));
            await NextCodeWindowAsync();
            Require(await access.ReauthenticateFinanceAsync(password, Code(Staff), default) == PlatformAccessResult.Success);
            Stage = "synthetic wallet adjustments";
            var billing = provider.GetRequiredService<IFinanceAdministration>();
            foreach (var id in new[] { atlas, lotus })
            {
                Require((await billing.AdjustAsync(id, CreditKind.ManualTopUp, id == atlas ? 100 : 50,
                    "Local QA credits", Guid.NewGuid(), default)).Succeeded);
                Require((await billing.AdjustAsync(id, CreditKind.PromotionalGrant, 10,
                    "Local QA promotion", Guid.NewGuid(), default)).Succeeded);
            }
            if (verifyAdmin)
            {
                Stage = "local prompt draft and persisted audit references";
                var draft = await provider.GetRequiredService<IProcessingAdministration>()
                    .SavePromptAsync(BillingService.ProductTitle, "QA draft for {{ProductName}}", 1, default);
                Require(draft.Success);
                var events = await access.ListAuditAsync(default);
                Require(events.Any(e => e is { Id: > 0, Action: "AiPromptSaved", EntityType: "AiPrompt" } && e.TargetId == draft.Id));
                Require(events.Any(e => e is { Action: "ManualTopUp", EntityType: "CreditWallet" } && e.TargetId == atlas));
                Require(events.Any(e => e is { Action: "ProjectCreated", EntityType: "Project", TargetId: > 0 }));
                Require(events.Any(e => e is { Action: "StoreCreated", EntityType: "Store", TargetId: > 0 }));
            }
        });
        await AsStaffAsync(Finance, async provider =>
        {
            Stage = "Finance boundaries and ledger";
            var access = provider.GetRequiredService<IPlatformStaffAccess>();
            Require(await access.AllowsAsync(PlatformAccess.ApprovePayments, default));
            Require(!await access.AllowsAsync(PlatformAccess.AdjustCredits, default));
            Require(!await access.AllowsAsync(PlatformAccess.ManageStaff, default));
            Require(!await access.AllowsAsync(PlatformAccess.ReadAudit, default));
            var billing = provider.GetRequiredService<IFinanceAdministration>();
            var wallets = (await billing.WalletsAsync(new(), default))!.Items;
            Require(wallets.Single(w => w.Workspace == atlas).Totals.Available == 110);
            Require(wallets.Single(w => w.Workspace == lotus).Totals.Available == 60);
            Require((await billing.HistoryAsync(new(), default))!.Items.Count == 4);
        });
        Console.WriteLine("Admin and Finance MFA, distinct permissions, four wallet entries and balances verified.");
    }

    private async Task AsStaffAsync(string email, Func<IServiceProvider, Task> action, bool setup = true,
        Func<CookieContainer, Task>? concurrentCheck = null)
    {
        var cookies = new CookieContainer();
        using var client = Client(cookies);
        await PostAsync(client, "/Admin/Login", new() { ["Input.Email"] = email,
            ["Input.Password"] = pickup.Read("Password", email) }, "/Admin/Challenge");
        using var blocked = await client.GetAsync("/Admin");
        Require(blocked.StatusCode == HttpStatusCode.Redirect);
        await PostAsync(client, "/Admin/Challenge", new() { ["Code"] = Code(email) }, "/Account/Home");
        using var admin = await client.GetAsync("/Admin");
        Require(admin.StatusCode == HttpStatusCode.OK);
        await WithTicketAsync(cookies, async provider =>
        {
            await action(provider);
            if (setup && verifyAdmin && email == Staff) await VerifyAdminPagesAsync(client);
            if (setup && fixtures != null && email == Staff)
                await ConfigurePass5Async(provider.GetRequiredService<IFinanceAdministration>());
        }, signOut: concurrentCheck == null);
        if (concurrentCheck != null) await concurrentCheck(cookies);
    }

    private async Task VerifyAdminPagesAsync(HttpClient client)
    {
        using var scope = services.CreateScope();
        var text = scope.ServiceProvider.GetRequiredService<Rawnaq.Web.Localization.UiText>();
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach (var culture in new[] { "ar", "en" })
            {
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                Stage = $"audit page ({culture})";
                var audit = WebUtility.HtmlDecode(await client.GetStringAsync($"/Admin/Audit?culture={culture}"));
                foreach (var key in new[] { "Action.StoreCreated", "Action.ProjectCreated", "Action.ManualTopUp",
                    "Action.AiPromptSaved", "EntityType.Store", "EntityType.Project", "EntityType.CreditWallet", "EntityType.AiPrompt" })
                {
                    Stage = $"audit page ({culture}) {key}";
                    Require(audit.Contains(text["Platform." + key], StringComparison.Ordinal));
                }
                Stage = $"pricing page ({culture})";
                var pricing = WebUtility.HtmlDecode(await client.GetStringAsync($"/Admin/Billing/pricing?culture={culture}"));
                Require(pricing.Split(text["Billing.NoEffectiveDate"], StringSplitOptions.None).Length - 1 ==
                    Enum.GetValues<BillingService>().Length);
                Require(!pricing.Contains("2000-01-01", StringComparison.Ordinal));
                Console.WriteLine($"Authenticated audit and unconfigured pricing verified ({culture}).");
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    private static Task NextCodeWindowAsync() =>
        Task.Delay(TimeSpan.FromSeconds(31 - DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30));

    private string Code(string address) => Authenticator.TestCode(pickup.Read("Mfa", address));

    private string Password(string address)
    {
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        pickup.Save("Password", address, password);
        return password;
    }
}
