using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Billing;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.UnitTests;

public sealed class SharedResourcesTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public void AuditCodesHaveExplicitLabelsAndUnknownCodesStayPrivate(string culture)
    {
        using var services = new ServiceCollection().AddLogging()
            .AddLocalization(options => options.ResourcesPath = "Resources").BuildServiceProvider();
        var resources = services.GetRequiredService<IStringLocalizer<SharedResources>>();
        var text = new UiText(resources);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var labels = resources.GetAllStrings(includeParentCultures: culture == "en").ToDictionary(item => item.Name);
            void Check(string key)
            {
                Assert.True(labels.ContainsKey(key), $"{culture} is missing {key}");
                Assert.False(string.IsNullOrWhiteSpace(text[key]));
                Assert.NotEqual(text["Ui.Unavailable"], text[key]);
                Assert.NotEqual(key, text[key]);
            }

            string[] actions =
            [
                "assign", "remove", "allow", "deny", "clear", "suspend", "reactivate", "bootstrap",
                "ProfileUpdated", "EmailChangeRequested", "EmailChanged", "TenantRenamed", "TenantLeft",
                "IdentityDeletionRequested", "IdentityDeletionCancelled", "TenantDeletionRequested",
                "TenantDeletionCancelled", "WorkspaceCreated", "StoreCreated", "StoreUpdated", "StoreArchived", "StoreRestored",
                "ProjectCreated", "ProjectUpdated", "ProjectPreferencesSaved", "ProjectArchived", "ProjectRestored",
                "ProjectUploadAdded", "ProjectUploadReplaced", "ProjectUploadRemoved", "ProjectMappingSaved",
                "ProjectProductAdded", "ProjectProductEdited", "ProjectProductRemoved", "ProjectProductsRemoved",
                "ProjectImagesMatched", "ProjectImageChanged", "ProjectImageRemoved", "ProjectImportConfirmed",
                nameof(CreditKind.ManualTopUp), nameof(CreditKind.PromotionalGrant), nameof(CreditKind.AdministrativeAdjustment),
                "PurchaseRequested", "PurchaseApproved", "PurchaseRejected", "PurchaseCancelled", "PaymentReceiptAccessed",
                "PackageSaved", "PaymentChannelSaved", "PriceVersionAdded", "QuoteAccepted", "ProcessingCreditsRefunded",
                "ProjectProcessingQueued", "ProjectProcessingCancelled", "ProjectProcessingRetryRequested",
                "AiProviderSaved", "AiPromptSaved", "AiPromptActivated", "AiWorkerSaved", "AiPlaygroundQueued",
                "GeminiSaved", "GeminiDraftStored", "Gemini_pause", "Gemini_resume", "Gemini_discard", "Gemini_revoke",
                "GeminiCatalogRequested", "GeminiTestRequested", "AiRoutesRolledBack", "AiRoutesActivated"
            ];
            string[] targets = ["User", "Account", "Store", "Project", "CreditWallet", "CreditPurchase", "CreditPackage",
                "PaymentChannel", "ServicePrice", "AiProcessing", "AiPrompt", "AiProvider", "AiWorker", "AiPlaygroundJob"];
            string[] reasons = ["RoleChange", "AccessReview", "Security", "Initialization", "AccountSettings",
                "StoreManagement", "CatalogIntake", "Billing", "AiProcessing"];
            foreach (var action in actions) Check("Platform.Action." + action);
            foreach (var target in targets) Check("Platform.EntityType." + target);
            foreach (var reason in reasons) Check("Platform.Reason." + reason);
            foreach (var role in PlatformAccess.Roles) Check("Platform.Role." + role);
            foreach (var permission in PlatformAccess.Permissions) Check(permission.Code);
            Check("Platform.System");
            Check("Platform.UnknownActor");
            Check("Platform.HiddenValue");
            Check("Platform.NoTargetId");
            Check("Platform.Target");
            Check("Platform.Actor");
            Check("Platform.Active");
            Check("Platform.Suspended");
            foreach (var status in new[] { "NoEffectiveDate", "Scheduled", "Free", "Active", "Inactive", "Unconfigured" })
                Check("Billing." + status);

            foreach (var (prefix, fallback) in new[] { ("Action", "UnknownAction"), ("EntityType", "UnknownTarget"), ("Reason", "UnknownReason") })
            {
                Check("Platform." + fallback);
                Assert.Equal(text["Platform." + fallback], text[$"Platform.{prefix}.<untrusted>"]);
            }
            Assert.Equal(text["Ui.Unavailable"], text["Unrelated.Missing"]);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public void AuditProjectionKeepsHistoricalReferencesSeparateAndHidesUntrustedData(string culture)
    {
        using var services = new ServiceCollection().AddLogging()
            .AddLocalization(options => options.ResourcesPath = "Resources").BuildServiceProvider();
        var text = new UiText(services.GetRequiredService<IStringLocalizer<SharedResources>>());
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var entry = new PlatformAudit(DateTime.UnixEpoch, 7, "Store", 7, "StoreCreated",
                "private@example.invalid", "private payload", "StoreManagement", "private trace") { Id = 9 };
            foreach (var (type, action, reason) in new[]
            {
                ("Store", "StoreCreated", "StoreManagement"), ("CreditWallet", "ManualTopUp", "Billing"),
                ("Project", "ProjectCreated", "CatalogIntake"), ("AiProcessing", "AiProviderSaved", "AiProcessing"),
                ("AiProvider", "AiProviderSaved", "AiProcessing"), ("Project", "ProjectProcessingQueued", "AiProcessing")
            })
            {
                var row = AuditRow.From(entry with { EntityType = type, Action = action, Reason = reason }, text);
                Assert.Equal(text["Platform.EntityType.User"] + " #7", row.Actor);
                Assert.Equal(text["Platform.EntityType." + type] + " #7", row.Target);
                Assert.Equal(text["Platform.Action." + action], row.Action);
                Assert.Equal(text["Platform.Reason." + reason], row.Reason);
                Assert.Equal(text["Platform.HiddenValue"], row.Before);
                Assert.Equal(text["Platform.HiddenValue"], row.After);
                Assert.Equal("#9", row.Reference);
                Assert.DoesNotContain("private", row.ToString());
            }
            var system = AuditRow.From(entry with { ActorId = null, EntityType = "User", Action = "bootstrap",
                Reason = "Initialization", Before = null, After = PlatformAccess.SuperAdmin }, text);
            Assert.Equal(text["Platform.System"], system.Actor);
            Assert.Equal(text["Platform.Role." + PlatformAccess.SuperAdmin], system.After);
            var unknown = AuditRow.From(entry with { ActorId = 0, EntityType = "private", TargetId = 0,
                Action = "private", Reason = "private", Before = PlatformAccess.ReadAudit + ":deny" }, text);
            Assert.Equal(text["Platform.UnknownActor"], unknown.Actor);
            Assert.Contains(text["Platform.UnknownTarget"], unknown.Target);
            Assert.Contains(text["Platform.NoTargetId"], unknown.Target);
            Assert.DoesNotContain("#0", unknown.Target);
            Assert.Contains(text[PlatformAccess.ReadAudit], unknown.Before);
            Assert.Contains(text["Platform.Action.deny"], unknown.Before);
            Assert.DoesNotContain("private", unknown.ToString());
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void BothLanguagesProvideTheSameMessageKeys()
    {
        using var services = new ServiceCollection().AddLogging()
            .AddLocalization(options => options.ResourcesPath = "Resources").BuildServiceProvider();
        var text = services.GetRequiredService<IStringLocalizer<SharedResources>>();
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var english = text.GetAllStrings(includeParentCultures: true).ToDictionary(item => item.Name);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ar");
            var arabic = text.GetAllStrings(includeParentCultures: false).ToDictionary(item => item.Name);

            Assert.NotEmpty(english);
            Assert.Equal(english.Keys.Order(), arabic.Keys.Order());
            foreach (var key in english.Keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(arabic[key].Value));
                Assert.NotEqual(english[key].Value, arabic[key].Value);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
