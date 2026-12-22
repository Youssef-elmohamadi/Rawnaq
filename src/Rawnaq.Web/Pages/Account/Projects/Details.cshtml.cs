using Microsoft.AspNetCore.Mvc;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages.Account.Projects;

[RequestSizeLimit(140 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 136 * 1024 * 1024)]
public sealed class DetailsModel(IProjects projects, UiText text) : ProjectPageModel(projects, text)
{
    public string Section { get; private set; } = "details";
    public override ProjectStep CurrentStep => Section switch
    {
        "preferences" => ProjectStep.Preferences,
        "upload" => ProjectStep.Upload,
        "mapping" => ProjectStep.Mapping,
        _ => ProjectStep.Information
    };
    public SheetPreview? Preview { get; private set; }
    public long? Catalog { get; private set; }
    public IReadOnlyDictionary<int, ProductField> SelectedMapping { get; private set; } = new Dictionary<int, ProductField>();
    public PreferencesFields Preferences { get; private set; } = new();
    public Guid Operation { get; } = Guid.NewGuid();
    public long? Replacement { get; private set; }
    public IntakePolicy Limits => Projects.Policy;

    protected override IReadOnlyList<BreadcrumbSpec> BreadcrumbTail => Section switch
    {
        "preferences" => [new(Labels["Project.Preferences"])],
        "upload" => [new(Labels["Project.Upload"])],
        "mapping" => [new(Labels["Project.Mapping"])],
        _ => []
    };

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromRoute] long projectId, string? section,
        long? catalog, int? sheet, CancellationToken token) =>
        await PrepareAsync(tenantId, projectId, section, catalog, sheet, token) ?? Page();

    public async Task<IActionResult> OnGetResumeAsync([FromRoute] long tenantId, [FromRoute] long projectId, CancellationToken token)
    {
        if (await LoadAsync(tenantId, projectId, token) is { } error) return error;
        if (ProjectJourney.ResumeStep(View.Row, View.Access) is not { } step) return To("./Details");
        if (step == ProjectStep.Information) return To("./Setup");

        var destination = ProjectJourney.Destination(step);
        return To(destination.Page, new { tenantId, projectId, section = destination.Section, culture = Culture });
    }

    public async Task<IActionResult> OnPostPreferencesAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        [Bind(Prefix = "Preferences")] PreferencesFields preferences, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, "preferences", null, null, token) is { } failure) return failure;
        Preferences = preferences;
        if (!ModelState.IsValid) return Page();
        var enhancements = (preferences.Enhancements ?? []).Aggregate(Enhancement.None, (left, right) => left | right);
        var result = await Projects.PreferencesAsync(tenantId, projectId, preferences.Version, enhancements,
            new(preferences.PrimaryColor, preferences.SecondaryColor, preferences.Audience, preferences.Language,
                preferences.Tone, preferences.Instructions), token);
        if (Error(result, "Preferences.") is { } error) return error;
        Notice("Project.PreferencesSaved");
        return To("./Details", new { tenantId, projectId, section = "upload", culture = Culture });
    }

    public async Task<IActionResult> OnPostUploadAsync([FromRoute] long tenantId, [FromRoute] long projectId, IFormFile? upload,
        Guid operation, long? replacement, bool confirmReplacement, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, "upload", null, null, token) is { } failure) return failure;
        Replacement = replacement;
        if (!ModelState.IsValid) return Page();
        if (replacement.HasValue && !confirmReplacement)
            return Error(new("Project.ReplaceConfirmationRequired", Field: "confirmReplacement"))!;
        if (upload is null) return Error(new("Project.FileEmpty", Field: "Upload"))!;
        await using var stream = upload.OpenReadStream();
        var result = await Projects.UploadAsync(tenantId, projectId, operation, upload.FileName, stream, replacement, token);
        if (Error(result) is { } error) return error;
        Notice("Project.UploadSaved");
        return To("./Details", new { tenantId, projectId, section = "upload", culture = Culture });
    }

    public async Task<IActionResult> OnPostTransferAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        [FromQuery] Guid operation, [FromQuery] string? name, [FromQuery] long? replacement, [FromQuery] bool confirmReplacement,
        CancellationToken token)
    {
        if (!ModelState.IsValid || name is null) return BadRequest(new { message = Labels["Project.FileName"] });
        if (replacement.HasValue && !confirmReplacement)
            return BadRequest(new { message = Labels["Project.ReplaceConfirmationRequired"] });
        var result = await Projects.UploadAsync(tenantId, projectId, operation, name, Request.Body, replacement, token);
        if (result.Error is null)
        {
            var files = await Projects.UploadsAsync(tenantId, projectId, token);
            return new JsonResult(new { message = Labels["Project.UploadSaved"], progress = ProjectImportProgress.From(files) });
        }
        return new JsonResult(new { message = Labels[result.Error] })
        {
            StatusCode = result.Error switch { "Project.Forbidden" => 403, "Project.Missing" => 404, _ => 400 }
        };
    }

    public async Task<IActionResult> OnPostRemoveAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        long upload, Guid version, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, "upload", null, null, token) is { } failure) return failure;
        if (!ModelState.IsValid) return Page();
        if (Error(await Projects.RemoveUploadAsync(tenantId, projectId, upload, version, token)) is { } error) return error;
        Notice("Project.UploadRemoved");
        return To("./Details", new { tenantId, projectId, section = "upload", culture = Culture });
    }

    public async Task<IActionResult> OnPostMapAsync([FromRoute] long tenantId, [FromRoute] long projectId, long catalog,
        int sheet, Guid version, Dictionary<int, ProductField> mapping, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, "mapping", catalog, sheet, token) is { } failure) return failure;
        SelectedMapping = mapping.Where(item => item.Value != ProductField.Ignore).ToDictionary(item => item.Key, item => item.Value);
        if (!ModelState.IsValid) return Page();
        var result = await Projects.MapAsync(tenantId, projectId, catalog, version, sheet, SelectedMapping, token);
        if (Error(result) is { } error) return error;
        Notice("Project.MappingSaved");
        var remaining = await Projects.UploadsAsync(tenantId, projectId, token);
        if (remaining.Any(file => file.Kind == UploadKind.Catalog && !file.Mapped))
            return To("./Details", new { tenantId, projectId, section = "mapping", culture = Culture });
        return To("./Review");
    }

    public async Task<IActionResult> OnPostArchiveAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        Guid version, bool archive, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, "details", null, null, token) is { } failure) return failure;
        if (!ModelState.IsValid) return Page();
        if (Error(await Projects.ArchiveAsync(tenantId, projectId, version, archive, token)) is { } error) return error;
        Notice(archive ? "Project.Archived" : "Project.Restored");
        return To("./Details");
    }

    public async Task<IActionResult> OnGetTemplateAsync([FromRoute] long tenantId, [FromRoute] long projectId, CancellationToken token)
    {
        if (await LoadAsync(tenantId, projectId, token) is { } error) return error;
        return File(Projects.ExampleTemplate(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "rawnaq-products-example.xlsx");
    }

    private async Task<IActionResult?> PrepareAsync(long workspace, long project, string? section, long? catalog, int? sheet, CancellationToken token)
    {
        if (await LoadAsync(workspace, project, token) is { } error) return error;
        Section = section switch
        {
            "preferences" => "preferences",
            "upload" when View.Row.Step >= ProjectStep.Upload => "upload",
            "mapping" when View.Row.Step >= ProjectStep.Upload => "mapping",
            _ => "details"
        };
        Preferences = PreferencesFields.From(View);
        if (Section is "upload" or "mapping") Uploads = await Projects.UploadsAsync(workspace, project, token);
        if (Section == "mapping")
        {
            Catalog = catalog ?? Uploads.FirstOrDefault(upload => upload.Kind == UploadKind.Catalog && !upload.Mapped)?.Id ??
                Uploads.FirstOrDefault(upload => upload.Kind == UploadKind.Catalog)?.Id;
            if (Catalog is { } id)
            {
                Preview = await Projects.PreviewAsync(workspace, project, id, sheet, token);
                if (Preview is not null) SelectedMapping = Preview.Mapping;
            }
        }
        return null;
    }

    public sealed class PreferencesFields
    {
        public Guid Version { get; set; }
        public Enhancement[]? Enhancements { get; set; }
        public string? PrimaryColor { get; set; }
        public string? SecondaryColor { get; set; }
        public string? Audience { get; set; }
        public ContentLanguage? Language { get; set; }
        public WritingTone? Tone { get; set; }
        public string? Instructions { get; set; }

        internal static PreferencesFields From(ProjectView view) => new()
        {
            Version = view.Version,
            Enhancements = Enum.GetValues<Enhancement>().Where(value => value != Enhancement.None && view.Enhancements.HasFlag(value)).ToArray(),
            PrimaryColor = view.Overrides.PrimaryColor, SecondaryColor = view.Overrides.SecondaryColor,
            Audience = view.Overrides.Audience, Language = view.Overrides.Language, Tone = view.Overrides.Tone,
            Instructions = view.Overrides.Instructions
        };
    }
}
