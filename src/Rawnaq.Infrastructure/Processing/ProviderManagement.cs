using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Infrastructure.Processing;

internal sealed partial class ProcessingService
{
    private static bool CurrencyChanged(AiProviderSettings old, AiProviderSettings next) =>
        old.Currency != null && !old.Currency.Equals(next.Currency, StringComparison.OrdinalIgnoreCase);

    internal static bool ValidLimits(AiProviderSettings s)
    {
        static bool Price(decimal? v) => v == null || v is >= 0 and <= 1000000 && decimal.Round(v.Value, 6) == v;
        var p = s.Policy;
        return s.Priority is >= 0 and <= 1000 && s.Concurrency is >= 1 and <= 32 && s.Retries is >= 0 and <= 4 &&
            s.TimeoutSeconds is >= 5 and <= 240 && s.DailyLimit is >= 1 and <= 10000 && p.Rpm is >= 1 and <= 10000 &&
            (p.Tpm == null || p.Tpm is >= 1 and <= 100000000) && Price(s.EstimatedCost) && s.EstimatedCost is not > 1000 &&
            Price(p.DailyBudget) && Price(p.MonthlyBudget) && p.DailyBudget != 0 && p.MonthlyBudget != 0 &&
            p.Prices.Length <= 100 && p.Prices.Select(r => r.Model).Distinct().Count() == p.Prices.Length &&
            p.Prices.All(r => AiContracts.ModelIdentifier(r.Model) && Price(r.Request) && Price(r.InputMillion) && Price(r.OutputMillion)) &&
            (s.Currency == null ? s.EstimatedCost == null && p.Prices.Length == 0 && p.DailyBudget == null && p.MonthlyBudget == null :
                s.Currency.Length == 3 && s.Currency.All(char.IsAsciiLetter)) &&
            (s.Kind != AiProviderKind.OpenRouter || s.Currency == "USD");
    }

    public Task<AiResult> ConfigureAsync(long? id, AiProviderSettings settings, string? project, string? key,
        bool confirmed, CancellationToken token) => AiContracts.External(settings.Kind)
        ? ConfigureCore(id, settings, project, key, confirmed, false, token)
        : SaveProviderAsync(id, settings, token);

    private Task<AiResult> ConfigureCore(long? id, AiProviderSettings settings, string? project, string? key,
        bool confirmed, bool legacy, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        var s = settings;
        if (string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > 120 || s.Name.Any(char.IsControl))
            return new("Ai.InvalidSettings", Field: "displayName");
        if (s.Environment != environment.EnvironmentName) return new("Ai.InvalidSettings", Field: "target");
        static bool Identifier(string? value) => value == null || value.Length <= 100 &&
            value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        var google = s.Kind == AiProviderKind.Gemini;
        if (!Identifier(project) || google && (string.IsNullOrEmpty(project) || project.Contains('_')) ||
            !Identifier(s.Policy.Organization) || s.Kind != AiProviderKind.OpenAI && s.Policy.Organization != null ||
            !google && s.Kind != AiProviderKind.OpenAI && project != null) return new("Ai.InvalidSettings", Field: "project");
        project = google ? project!.ToLowerInvariant() : project ?? "";
        if (!ValidLimits(s) || s.Policy.Archived || s.Model != "" && !AiContracts.ModelIdentifier(s.Model) ||
            s.Services.Any(x => !AiContracts.Supports(s.Kind, x)) || s.Services.Length > 16 ||
            !legacy && s.Services.Length == 0) return new("Ai.InvalidSettings");
        if (gateway.Origin(s) is not { } endpoint) return new("Ai.EndpointDenied", Field: "baseUrl");
        var replace = !string.IsNullOrWhiteSpace(key);
        if (!id.HasValue && !replace) return new("Ai.KeyMissing", Field: "credential");
        if (replace && (key!.Length > 512 || key.Any(c => c < '!' || c > '~') ||
            Json(s).Contains(key, StringComparison.OrdinalIgnoreCase) || project.Contains(key, StringComparison.OrdinalIgnoreCase)))
            return new("Ai.Failure.InvalidKey", Field: "credential");
        if (replace && !confirmed) return new("Ai.FreeRequired", Field: "confirmed");
        var rows = await Providers.ToListAsync(token);
        var row = rows.SingleOrDefault(r => r.Id == id);
        if (id.HasValue && row?.Version != s.Version) return new("Ai.Conflict");
        if (rows.Any(r => r.Id != id && Document(r) is { } d &&
            (google && d.Public.Kind == s.Kind && d.Project == project || d.Public.Name.Equals(s.Name.Trim(), StringComparison.OrdinalIgnoreCase))))
            return new("Ai.DuplicateProject", Field: "displayName");
        if (row is null && rows.Count >= 100) return new("Ai.OperationLimit");
        var doc = row is null ? null : Document(row);
        if (doc != null)
        {
            var old = doc.Public;
            if (old.Kind != s.Kind || old.Policy.Archived || doc.Project != null &&
                (doc.Project != project || old.Environment != s.Environment || gateway.Origin(old) != endpoint ||
                 old.Policy.Organization != s.Policy.Organization)) return new("Ai.Conflict");
            if (legacy) s = old with { Name = s.Name, DailyLimit = s.DailyLimit };
            if (CurrencyChanged(old, s)) return new("Ai.InvalidSettings", Field: "currency");
            if (doc.Live != null && replace && (s.Name != old.Name || s.DailyLimit != old.DailyLimit))
                return new("Ai.SeparateRotation");
        }
        if (row == null)
        {
            row = new();
            Providers.Add(row);
            await database.SaveChangesAsync(token);
        }
        doc ??= new(s with { Active = false, Services = [] });
        if (!legacy && doc.Public.Services.Except(s.Services).Any()) return new("Ai.InUse");
        doc.Project = project;
        doc.Public = s with { Name = s.Name.Trim(), Active = doc.Public.Active && doc.Live != null, Services = doc.Public.Services,
            Currency = s.Currency?.ToUpperInvariant(), Policy = s.Policy with { BaseUrl = endpoint,
                Allowed = legacy ? doc.Public.Policy.Allowed : s.Services.Distinct().ToArray() } };
        if (replace)
        {
            var slot = new GeminiCredential { SavedUtc = Now, UnbilledConfirmedUtc = google ? Now : null, AuthorizedUtc = Now };
            try { slot.Ciphertext = Protector(row.Id, doc, slot.Version).Protect(key!); }
            catch (CryptographicException) { return new("Ai.KeyLocked"); }
            if (OpenKey(row.Id, doc, slot) != key) return new("Ai.KeyLocked");
            doc.Draft = slot;
            doc.Connection = null;
        }
        Save(row, doc);
        Audit(actor, "AiProvider", row.Id, replace ? "AiKeyStored" : "AiProviderSaved");
        return new(Id: row.Id);
    }, token);

    public Task<AiResult> ManualAsync(long id, Guid version, string model, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
        var row = await Providers.SingleOrDefaultAsync(r => r.Id == id, token);
        if (row?.Version != version) return new("Ai.Conflict");
        var doc = Document(row);
        var slot = doc.Draft ?? doc.Live;
        if (doc.Public.Kind != AiProviderKind.Custom || doc.Public.Policy.Archived || slot == null ||
            !AiContracts.ModelIdentifier(model) || OpenKey(id, doc, slot) is not { } key || model.Contains(key) ||
            slot.CatalogError is AiFailure.InvalidKey or AiFailure.Restricted || slot.Models.Length >= 100)
            return new("Ai.InvalidSettings");
        if (slot.Models.All(m => m.Id != model)) slot.Models = [..slot.Models, new(model, true)];
        slot.CatalogError = AiFailure.None;
        slot.RefreshedUtc = Now;
        Save(row, doc);
        Audit(actor, "AiProvider", id, "AiManualModel");
        return new(Id: id);
    }, token);
}
