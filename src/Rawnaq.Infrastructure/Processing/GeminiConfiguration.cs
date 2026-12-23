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
    public AiFailure? Connection { get; set; }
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
    public DateTime? UnbilledConfirmedUtc { get; set; }
    public DateTime? AuthorizedUtc { get; set; }
    public bool Approved(AiProviderKind kind) =>
        kind == AiProviderKind.Gemini ? UnbilledConfirmedUtc.HasValue : AuthorizedUtc.HasValue;
    public Guid Version { get; set; } = Guid.NewGuid();
    public string Ciphertext { get; set; } = "";
    public DateTime SavedUtc { get; set; }
    public DateTime? RefreshedUtc { get; set; }
    public AiFailure CatalogError { get; set; }
    public CatalogModel[] Models { get; set; } = [];
    public Dictionary<string, ModelCheck> BasicChecks { get; set; } = [];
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
        protection.CreateProtector(doc.Public.Kind == AiProviderKind.Gemini ? "Rawnaq.Gemini.Key.v1" :
            $"Rawnaq.Provider.v1/{doc.Public.Kind}/{doc.Public.Policy.BaseUrl}/{doc.Public.Policy.Organization}", environment.EnvironmentName, id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            doc.Project!, version.ToString("N"));

    private string? OpenKey(long id, ProviderDocument doc, GeminiCredential? slot)
    {
        if (slot == null || !slot.Approved(doc.Public.Kind) || doc.Project is null || doc.Public.Environment != environment.EnvironmentName ||
            !AiContracts.External(doc.Public.Kind) || gateway.Origin(doc.Public) == null || string.IsNullOrWhiteSpace(slot.Ciphertext)) return null;
        try { return Protector(id, doc, slot.Version).Unprotect(slot.Ciphertext); }
        catch (CryptographicException) { return null; }
    }

    private string? CatalogProblem(long id, ProviderDocument doc, GeminiCredential? slot)
    {
        if (slot is null) return "Ai.KeyMissing";
        if (gateway.Origin(doc.Public) == null) return "Ai.EndpointDenied";
        if (!slot.Approved(doc.Public.Kind)) return "Ai.FreeRequired";
        if (OpenKey(id, doc, slot) is null) return "Ai.KeyLocked";
        if (slot.CatalogError != AiFailure.None) return "Ai.Failure." + slot.CatalogError;
        if (slot.RefreshedUtc is null || slot.RefreshedUtc < Now.AddDays(-7)) return "Ai.Stale";
        return null;
    }

    private string? VerifiedModel(long id, ProviderDocument doc, GeminiCredential? slot, string model)
    {
        if (CatalogProblem(id, doc, slot) is { } error) return error;
        return CheckModel(slot!, model);
    }

    private string? CheckModel(GeminiCredential slot, string model)
    {
        if (!slot.Models.Any(m => m.Id == model && m.Candidate)) return "Ai.Failure.ModelUnavailable";
        if (!slot.Checks.TryGetValue(model, out var check) || check.AtUtc < Now.AddDays(-7)) return "Ai.TestRequired";
        return check.Outcome == AiFailure.None ? null : "Ai.Failure." + check.Outcome;
    }

    public Task<AiResult> SaveGeminiAsync(long? id, Guid version, string? name, string? project, string? target,
        int dailyLimit, string? key, bool confirmed, CancellationToken token) =>
        ConfigureCore(id, new(name ?? "", AiProviderKind.Gemini, "", false, [], 0, false, 30, 1, 1, dailyLimit,
            target ?? "", null, null, version), project, key, confirmed, true, token);

    public Task<AiResult> CredentialAsync(long id, Guid version, string action, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        var row = await Providers.SingleOrDefaultAsync(r => r.Id == id, token);
        if (row?.Version != version) return new("Ai.Conflict");
        var doc = Document(row);
        var external = AiContracts.External(doc.Public.Kind);
        if (doc.Public.Policy.Archived && action is not ("restore" or "delete")) return new("Ai.Conflict");
        switch (action)
        {
            case "archive":
            case "restore":
                doc.Public = doc.Public with { Active = false, Policy = doc.Public.Policy with { Archived = action == "archive" } };
                break;
            case "delete":
                var records = await Providers.OrderBy(p => p.Id).ToListAsync(token);
                var table = Document(records[0]).Routing;
                if (!doc.Public.Policy.Archived || await Operations.AnyAsync(o => o.ProviderId == id, token) ||
                    await Attempts.AnyAsync(a => a.ProviderId == id, token) ||
                    await Operations.AnyAsync(o => o.State == AiOperationState.Pending || o.State == AiOperationState.Running, token) ||
                    table != null && table.Pins.Values.Concat(table.Previous?.Values ?? Enumerable.Empty<string>())
                        .SelectMany(Chain).Any(pin => pin.StartsWith($"{id}/", StringComparison.Ordinal))) return new("Ai.InUse");
                if (records[0].Id == id && table != null)
                {
                    if (records.Count == 1 && table.Pins.Count != 0) return new("Ai.InUse");
                    if (records.Count > 1)
                    {
                        var next = Document(records[1]);
                        next.Routing = table;
                        Save(records[1], next);
                    }
                }
                Providers.Remove(row);
                Audit(actor, "AiProvider", id, "AiProviderDeleted");
                return new();
            case "revoke" when external:
                doc.Live = doc.Draft = null;
                doc.Connection = null;
                doc.Public = doc.Public with { Active = false };
                break;
            case "discard" when external: doc.Draft = null; doc.Connection = null; break;
            case "pause": doc.Public = doc.Public with { Active = false }; break;
            case "resume" when !external:
                doc.Public = doc.Public with { Active = true };
                break;
            case "resume":
                if (!health.Online) return new("Ai.ExecutorOffline");
                var routing = Document(await Providers.AsNoTracking().OrderBy(p => p.Id).FirstAsync(token)).Routing;
                var assigned = routing?.Pins.Values.SelectMany(Chain).Where(pin => pin.StartsWith($"{id}/", StringComparison.Ordinal)).Distinct().ToArray();
                if (assigned is not { Length: > 0 }) return new("Ai.NoRoute");
                foreach (var pin in assigned)
                {
                    if (!pin.StartsWith($"{id}/{doc.Live?.Version:N}/", StringComparison.Ordinal)) return new("Ai.TestRequired");
                    var model = PinModel(pin);
                    if (VerifiedModel(id, doc, doc.Live, model) is { } problem) return new(problem);
                    if (Pin(new(id, doc.Public with { Model = model }, doc.Live!.Version,
                        doc.Live.Models.Single(m => m.Id == model).Version)) != pin) return new("Ai.RouteInvalid");
                }
                doc.Public = doc.Public with { Active = true };
                break;
            default: return new("Ai.InvalidSettings");
        }
        Save(row, doc);
        Audit(actor, "AiProvider", id, "AiProvider_" + action);
        return new(Id: id);
    }, token);

    public async Task<AiResult> RefreshAsync(long id, Guid version, CancellationToken token)
    {
        Guid revision = default;
        ProviderDocument? request = null;
        string? key = null;
        var start = await WriteAsync<AiResult>(async () =>
        {
            if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
            var row = await Providers.SingleOrDefaultAsync(r => r.Id == id, token);
            if (row?.Version != version) return new("Ai.Conflict");
            var doc = Document(row);
            request = doc;
            if (doc.Public.Policy.Archived) return new("Ai.Conflict");
            if (!AiContracts.External(doc.Public.Kind))
            {
                doc.RefreshStarted = Now;
                doc.Connection = (await WorkersCoreAsync(token)).Any(w => SupportsWorker(w, doc.Public, true, Now))
                    ? AiFailure.None : AiFailure.Unavailable;
                Save(row, doc);
                Audit(actor, "AiProvider", id, "AiConnection");
                return new(Id: id);
            }
            var slot = doc.Draft ?? doc.Live;
            if (slot is null) return new("Ai.KeyMissing");
            if (!slot.Approved(doc.Public.Kind)) return new("Ai.FreeRequired");
            if (doc.RefreshStarted > Now.AddSeconds(-20)) return new("Ai.PlaygroundLimit");
            doc.Connection = null;
            key = OpenKey(id, doc, slot);
            if (key is null) return new("Ai.KeyLocked");
            doc.RefreshStarted = Now;
            Save(row, doc);
            revision = row.Version;
            Audit(actor, "AiProvider", id, "AiConnection");
            return new();
        }, token);
        if (!start.Success) return start;
        if (start.Id != null) return request!.Connection == AiFailure.None ? start : new("Ai.WorkerUnavailable");
        var (error, models) = request!.Public.Kind == AiProviderKind.Gemini ? await gemini.ListAsync(key!, token)
            : await gateway.ListAsync(request, key!, token);
        database.ChangeTracker.Clear();
        var saved = await WriteAsync<AiResult>(async () =>
        {
            var row = await Providers.SingleOrDefaultAsync(r => r.Id == id, token);
            if (row?.Version != revision) return new("Ai.Conflict");
            var doc = Document(row);
            var slot = (doc.Draft ?? doc.Live)!;
            doc.Connection = slot.CatalogError = error;
            if (error == AiFailure.None)
            {
                var prior = slot.Models.ToDictionary(m => m.Id);
                slot.Checks = slot.Checks.Where(c => models.Any(m => m.Candidate && m.Id == c.Key &&
                    prior.GetValueOrDefault(m.Id) == m)).ToDictionary();
                slot.BasicChecks = slot.BasicChecks.Where(c => models.Any(m => m.Candidate && m.Id == c.Key &&
                    prior.GetValueOrDefault(m.Id) == m)).ToDictionary();
                slot.Models = models;
                slot.RefreshedUtc = Now;
            }
            else if (error is AiFailure.InvalidKey or AiFailure.Restricted) { slot.Checks.Clear(); slot.BasicChecks.Clear(); }
            Save(row, doc);
            return new(Id: id);
        }, CancellationToken.None);
        return !saved.Success || error == AiFailure.None ? saved : new("Ai.Failure." + error);
    }
}
