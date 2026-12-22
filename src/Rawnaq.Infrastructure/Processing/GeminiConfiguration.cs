using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Infrastructure.Processing;

// Only Public is eligible for snapshots and worker/admin DTOs. Legacy flat JSON remains readable.
internal sealed class ProviderDocument(AiProviderSettings @public)
{
    public AiProviderSettings Public { get; set; } = @public;
    public string? Project { get; set; }
    public GeminiCredential? Live { get; set; }
    public GeminiCredential? Draft { get; set; }
    public DateTime? RefreshStarted { get; set; }
    public DateTime? BackoffUntil { get; set; }
    public RouteTable? Routing { get; set; }
    public override string ToString() => nameof(ProviderDocument);
}

internal sealed class GeminiCredential
{
    public Guid Version { get; set; } = Guid.NewGuid();
    public string Ciphertext { get; set; } = "";
    public DateTime SavedUtc { get; set; }
    public DateTime? RefreshedUtc { get; set; }
    public AiFailure CatalogError { get; set; }
    public CatalogModel[] Models { get; set; } = [];
    public Dictionary<string, ModelCheck> Checks { get; set; } = [];
}

internal sealed partial class ProcessingService
{
    private static ProviderDocument Document(AiProviderRecord row)
    {
        using var data = JsonDocument.Parse(row.Settings);
        return data.RootElement.TryGetProperty("Public", out _) ? Read<ProviderDocument>(row.Settings)
            : new(Read<AiProviderSettings>(row.Settings));
    }

    private static void Save(AiProviderRecord row, ProviderDocument doc)
    {
        row.Version = Guid.NewGuid();
        doc.Public = doc.Public with { Version = row.Version };
        row.Settings = Json(doc);
    }

    private IDataProtector Protector(long id, ProviderDocument doc, Guid version) =>
        protection.CreateProtector("Rawnaq.Gemini.Key.v1", environment.EnvironmentName, id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            doc.Project!, version.ToString("N"));

    private string? OpenKey(long id, ProviderDocument doc, GeminiCredential? slot)
    {
        if (slot is null || doc.Project is null || doc.Public.Environment != environment.EnvironmentName) return null;
        try { return Protector(id, doc, slot.Version).Unprotect(slot.Ciphertext); }
        catch (CryptographicException) { return null; }
    }

    private string? CatalogProblem(long id, ProviderDocument doc, GeminiCredential? slot)
    {
        if (slot is null) return "Ai.KeyMissing";
        if (OpenKey(id, doc, slot) is null) return "Ai.KeyLocked";
        if (slot.CatalogError != AiFailure.None) return "Ai.Failure." + slot.CatalogError;
        if (slot.RefreshedUtc is null || slot.RefreshedUtc < Now.AddDays(-7)) return "Ai.Stale";
        return null;
    }

    private string? VerifiedModel(long id, ProviderDocument doc, GeminiCredential? slot, string model)
    {
        if (CatalogProblem(id, doc, slot) is { } error) return error;
        if (!slot!.Models.Any(m => m.Id == model && m.Candidate)) return "Ai.Failure.ModelUnavailable";
        if (!slot.Checks.TryGetValue(model, out var check) || check.AtUtc < Now.AddDays(-7)) return "Ai.TestRequired";
        return check.Outcome == AiFailure.None ? null : "Ai.Failure." + check.Outcome;
    }

    public Task<AiResult> SaveGeminiAsync(long? id, Guid version, string? name, string? project, string? target,
        int dailyLimit, string? key, bool confirmed, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120 || name.Any(char.IsControl))
            return new("Ai.InvalidSettings", Field: "displayName");
        if (target != environment.EnvironmentName) return new("Ai.InvalidSettings", Field: "target");
        if (project is not { Length: >= 1 and <= 100 } || !project.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            return new("Ai.InvalidSettings", Field: "project");
        if (dailyLimit is < 1 or > 10000) return new("Ai.InvalidSettings", Field: "dailyLimit");
        var replace = !string.IsNullOrWhiteSpace(key);
        if (replace && (key!.Length > 512 || key.Any(c => c < '!' || c > '~') ||
            name.Contains(key, StringComparison.Ordinal) || project.Contains(key, StringComparison.Ordinal)))
            return new("Ai.Failure.InvalidKey", Field: "credential");
        if (replace && !confirmed) return new("Ai.FreeRequired", Field: "confirmed");

        project = project.ToLowerInvariant();
        var rows = await Providers.ToListAsync(token);
        var row = rows.SingleOrDefault(r => r.Id == id);
        if (id.HasValue && row?.Version != version) return new("Ai.Conflict");
        if (rows.Any(r => r.Id != id && Document(r) is { } d &&
            (d.Project == project || d.Public.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))))
            return new("Ai.DuplicateProject", Field: "project");
        if (row is null && rows.Count >= 100) return new("Ai.OperationLimit");
        var doc = row is null ? null : Document(row);
        if (doc is not null && (doc.Public.Kind != AiProviderKind.Gemini || doc.Project != null &&
            (doc.Project != project || doc.Public.Environment != target))) return new("Ai.Conflict");
        if (row is null)
        {
            row = new();
            Providers.Add(row);
            await database.SaveChangesAsync(token);
        }
        doc ??= new(new(name, AiProviderKind.Gemini, "", false, [], 0, false, 30, 1, 1, dailyLimit, target, null, null, Guid.Empty));
        if (doc.Project is null)
            doc.Public = doc.Public with { Active = false, Model = "", Services = [], AllowFallback = false,
                EstimatedCost = null, Currency = null, Environment = target, Concurrency = 1, TimeoutSeconds = 30, Retries = 1 };
        doc.Project = project;
        doc.Public = doc.Public with { Name = name.Trim(), DailyLimit = dailyLimit };
        if (replace)
        {
            var slot = new GeminiCredential { SavedUtc = Now };
            try { slot.Ciphertext = Protector(row.Id, doc, slot.Version).Protect(key!); }
            catch (CryptographicException) { return new("Ai.KeyLocked"); }
            if (OpenKey(row.Id, doc, slot) != key) return new("Ai.KeyLocked");
            doc.Draft = slot;
        }
        Save(row, doc);
        Audit(actor, "AiProvider", row.Id, replace ? "GeminiDraftStored" : "GeminiSaved");
        return new(Id: row.Id);
    }, token);

    public Task<AiResult> CredentialAsync(long id, Guid version, string action, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        var row = await Providers.SingleOrDefaultAsync(r => r.Id == id, token);
        if (row?.Version != version || Document(row) is not { Public.Kind: AiProviderKind.Gemini } doc) return new("Ai.Conflict");
        switch (action)
        {
            case "revoke":
                doc.Live = doc.Draft = null;
                doc.Public = doc.Public with { Active = false };
                break;
            case "discard": doc.Draft = null; break;
            case "pause": doc.Public = doc.Public with { Active = false }; break;
            case "resume":
                if (VerifiedModel(id, doc, doc.Live, doc.Public.Model) is { } problem) return new(problem);
                doc.Public = doc.Public with { Active = true };
                break;
            default: return new("Ai.InvalidSettings");
        }
        Save(row, doc);
        Audit(actor, "AiProvider", id, "Gemini_" + action);
        return new(Id: id);
    }, token);

    public async Task<AiResult> RefreshAsync(long id, Guid version, CancellationToken token)
    {
        Guid revision = default;
        string? key = null;
        var start = await WriteAsync<AiResult>(async () =>
        {
            if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
            var row = await Providers.SingleOrDefaultAsync(r => r.Id == id, token);
            if (row?.Version != version) return new("Ai.Conflict");
            var doc = Document(row);
            var slot = doc.Draft ?? doc.Live;
            if (slot is null) return new("Ai.KeyMissing");
            if (doc.RefreshStarted > Now.AddSeconds(-20)) return new("Ai.PlaygroundLimit");
            key = OpenKey(id, doc, slot);
            if (key is null) return new("Ai.KeyLocked");
            doc.RefreshStarted = Now;
            Save(row, doc);
            revision = row.Version;
            Audit(actor, "AiProvider", id, "GeminiCatalogRequested");
            return new();
        }, token);
        if (!start.Success) return start;
        var (error, models) = await gemini.ListAsync(key!, token);
        database.ChangeTracker.Clear();
        var saved = await WriteAsync<AiResult>(async () =>
        {
            var row = await Providers.SingleAsync(r => r.Id == id, token);
            if (row.Version != revision) return new("Ai.Conflict");
            var doc = Document(row);
            var slot = (doc.Draft ?? doc.Live)!;
            slot.CatalogError = error;
            if (error == AiFailure.None)
            {
                slot.Models = models;
                slot.RefreshedUtc = Now;
                slot.Checks = slot.Checks.Where(c => models.Any(m => m.Candidate && m.Id == c.Key)).ToDictionary();
            }
            Save(row, doc);
            return new(Id: id);
        }, CancellationToken.None);
        return !saved.Success || error == AiFailure.None ? saved : new("Ai.Failure." + error);
    }
}
