using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Stores;
using Rawnaq.Domain.Stores;
using Rawnaq.Web.Localization;

namespace Rawnaq.Web.Pages.Account.Stores;

[Authorize(Policy = IdentityAccess.ActiveMerchantPolicy)]
[EnableRateLimiting("MerchantTeamAttempts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(StoreValidation.MaxLogoBytes + 256 * 1024)]
public sealed class EditModel(IStores stores, UiText text) : PageModel
{
    public long Workspace { get; private set; }
    public long? StoreId { get; private set; }
    public string WorkspaceName { get; private set; } = "";
    public string? StoreName { get; private set; }
    public bool CanManage { get; private set; }
    public bool HasLogo { get; private set; }
    public bool Stale { get; private set; }
    [BindProperty] public EditFields Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromRoute] long? storeId, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(tenantId, storeId, cancellationToken);
        if (loaded.Error is not null) return loaded.Error;
        Input = loaded.Details is { } current ? EditFields.From(current) : new EditFields { Version = Guid.NewGuid() };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync([FromRoute] long tenantId, [FromRoute] long? storeId, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(tenantId, storeId, cancellationToken);
        if (loaded.Error is not null) return loaded.Error;
        if (Input.Logo is { Length: > StoreValidation.MaxLogoBytes }) Error("Logo", "Store.LogoSize");
        foreach (var issue in StoreValidation.Validate(Input.ToStore(), CanManage)) Error(issue.Key, issue.Value);
        if (!ModelState.IsValid) return Page();

        await using var logo = Input.Logo?.OpenReadStream();
        var result = await stores.SaveAsync(tenantId, storeId, Input.Version, Input.ToStore(), logo, Input.RemoveLogo, cancellationToken);
        if (result.Outcome == StoreOutcome.Saved)
        {
            TempData["StoreNotice"] = storeId.HasValue ? "Store.Saved" : "Store.Created";
            return RedirectToPage("./Details", new { tenantId, storeId = result.Id, culture = CultureInfo.CurrentUICulture.Name });
        }
        if (result.Outcome == StoreOutcome.Forbidden) return Forbid();
        if (result.Outcome == StoreOutcome.Missing) return NotFound();
        foreach (var item in result.Errors ?? new Dictionary<string, string>()) Error(item.Key, item.Value);
        if (result.Outcome == StoreOutcome.Conflict)
        {
            Stale = true;
            ModelState.AddModelError("", text["Store.Conflict"]);
        }
        if (result.Outcome == StoreOutcome.StorageUnavailable) Error("Logo", "Store.StorageUnavailable");
        return Page();
    }

    private void Error(string field, string key) => ModelState.AddModelError("Input." + field, text[key]);

    private async Task<(IActionResult? Error, StoreDetails? Details)> LoadAsync(long tenantId, long? storeId, CancellationToken token)
    {
        Workspace = tenantId;
        StoreId = storeId;
        var view = storeId is { } id ? await stores.ReadAsync(tenantId, id, token) : null;
        var access = storeId.HasValue ? view?.Access : await stores.AccessAsync(tenantId, token);
        if (access is null) return (NotFound(), null);
        if (storeId.HasValue ? !access.EditBrand || view!.Store.Summary.Archived : !access.Manage) return (Forbid(), null);
        WorkspaceName = access.Workspace;
        StoreName = view?.Store.Summary.Name;
        CanManage = access.Manage;
        HasLogo = view?.Store.Summary.HasLogo == true;
        return (null, view?.Store);
    }

    public sealed class EditFields
    {
        public Guid Version { get; set; }
        public string? Name { get; set; }
        public string? Website { get; set; }
        public StorePlatform? Platform { get; set; }
        public string? Category { get; set; }
        public string? Description { get; set; }
        public IFormFile? Logo { get; set; }
        public bool RemoveLogo { get; set; }
        public string? PrimaryColor { get; set; }
        public string? SecondaryColor { get; set; }
        public string? Audience { get; set; }
        public ContentLanguage? Language { get; set; }
        public WritingTone? Tone { get; set; }
        public string? Instructions { get; set; }

        internal StoreInput ToStore() => new(Name, Website, Platform, Category, Description,
            new(PrimaryColor, SecondaryColor, Audience, Language, Tone, Instructions));

        internal static EditFields From(StoreDetails store) => new()
        {
            Version = store.Summary.Version, Name = store.Summary.Name, Website = store.Summary.Website,
            Platform = store.Summary.Platform, Category = store.Summary.Category, Description = store.Description,
            PrimaryColor = store.Profile.PrimaryColor, SecondaryColor = store.Profile.SecondaryColor,
            Audience = store.Profile.Audience, Language = store.Profile.Language, Tone = store.Profile.Tone,
            Instructions = store.Profile.Instructions
        };
    }
}
