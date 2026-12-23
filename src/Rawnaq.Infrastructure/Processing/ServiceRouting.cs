using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Infrastructure.Processing;

internal sealed class RouteTable
{
    public Dictionary<BillingService, string> Pins { get; set; } = [];
    public Dictionary<BillingService, string>? Previous { get; set; }
}

internal sealed partial class ProcessingService
{
    private sealed record RouteState(Dictionary<long, ProviderDocument> Documents, RouteTable Table,
        Dictionary<BillingService, AiPromptRecord> Templates, IReadOnlyList<WorkerView> Workers, string Revision);
    private sealed record Decision(AiProviderView? Route, bool Online, string? Problem);
    private static readonly BillingService[] Services = Enum.GetValues<BillingService>();

    private async Task<RouteState> RouteStateAsync(IReadOnlyList<WorkerView> workers, CancellationToken token)
    {
        var rows = await Providers.AsNoTracking().OrderBy(r => r.Id).ToListAsync(token);
        var docs = rows.ToDictionary(r => r.Id, Document);
        var templates = await Prompts.AsNoTracking().Where(p => p.Active).OrderBy(p => p.Service).ToDictionaryAsync(p => p.Service, token);
        var revision = Json(new { Providers = rows.Select(r => r.Version), Prompts = templates.Values.Select(t => t.Id),
            Workers = workers.OrderBy(w => w.Id).Select(w => new { w.Id, w.Settings.Version, w.Models, w.ImageReady, Online = w.SeenUtc >= Now.AddMinutes(-2) }) });
        return new(docs, docs.Values.FirstOrDefault()?.Routing ?? new(), templates, workers,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(revision))));
    }

    private static string[] Chain(string value) => value.Split('|').Where(v => v != "priority").ToArray();
    private static string PinModel(string pin) => Uri.UnescapeDataString(pin.Split('/')[2]);
    private static string Pin(AiProviderView route)
    {
        var reference = $"{route.Id}/{route.Credential?.ToString("N") ?? "local"}/{route.Settings.Model.Replace("/", "%2F", StringComparison.Ordinal)}";
        return route.ModelVersion == null ? reference :
            reference + "/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(route.ModelVersion)));
    }

    private IEnumerable<AiProviderView> Choices(RouteState state, BillingService service, bool draft)
    {
        foreach (var (id, doc) in state.Documents)
        {
            var settings = doc.Public;
            if (settings.Policy.Archived) continue;
            if (LocalAllowed(settings, service)) yield return new(id, settings);
            if (!AiContracts.External(settings.Kind) || !AiContracts.Supports(settings.Kind, service) ||
                settings.Policy.Allowed?.Contains(service) == false) continue;
            if (!draft && !settings.Active) continue;
            foreach (var slot in new[] { doc.Live, draft ? doc.Draft : null })
            {
                if (slot is null || CatalogProblem(id, doc, slot) != null) continue;
                foreach (var model in slot.Checks.Keys)
                    if (CheckModel(slot, model) is null && slot.Checks[model].Image == AiContracts.IsImage(service))
                        yield return new(id, settings with { Model = model, Active = true }, slot.Version,
                            slot.Models.Single(m => m.Id == model).Version);
            }
        }
    }

    private Decision Decide(RouteState state, BillingService service, bool automatic = false)
    {
        bool Online(AiProviderView r) => r.Credential.HasValue ? health.Online :
            state.Workers.Any(w => SupportsWorker(w, r.Settings, true, Now));
        var selection = automatic ? "auto" : state.Table.Pins.GetValueOrDefault(service, "auto");
        var chain = Chain(selection);
        var pin = chain.First();
        if (pin == "off") return new(null, false, "Ai.Paused");
        var list = Choices(state, service, false).OrderBy(r => r.Settings.Priority).ThenBy(r => r.Id).ToArray();
        var eligible = chain.Select(v => list.SingleOrDefault(r => Pin(r) == v)).OfType<AiProviderView>().ToArray();
        if (selection.StartsWith("priority|", StringComparison.Ordinal))
            eligible = eligible.OrderBy(r => r.Settings.Priority).ThenBy(r => r.Id).ToArray();
        var route = pin == "auto" ? list.FirstOrDefault(r => !r.Credential.HasValue) :
            eligible.Any(r => Pin(r) == pin) ? eligible[0] : null;
        if (route is null)
        {
            var parts = pin.Split('/');
            if (parts.Length is 3 or 4 && long.TryParse(parts[0], out var id) && state.Documents.TryGetValue(id, out var doc))
            {
                var missing = AiContracts.External(doc.Public.Kind) ? VerifiedModel(id, doc, doc.Live, PinModel(pin)) : null;
                return new(new(id, doc.Public with { Model = PinModel(pin), Active = false }), false,
                    missing ?? (doc.Public.Active ? "Ai.RouteInvalid" : "Ai.Paused"));
            }
            return new(null, false, service is BillingService.BackgroundGeneration or BillingService.ImageVariation
                ? "Ai.NoAdapter" : "Ai.NoRoute");
        }
        if (eligible.Length > 1 && route.Settings.AllowFallback)
            route = route with { Alternatives = eligible.Skip(1).Where(r => r.Settings.AllowFallback).ToArray() };
        if (!Online(route) && route.Settings.AllowFallback)
        {
            // Automatic routes never widen the data boundary. Explicit chains are included in consent.
            var options = pin == "auto" ? list.Where(r => !r.Credential.HasValue).ToArray() : route.Alternatives;
            var index = Array.FindIndex(options, r => Online(r) && !(state.Documents[r.Id].BackoffUntil > Now));
            if (index >= 0)
                route = options[index] with { OfflinePrimary = route.Id,
                    Alternatives = pin == "auto" ? [] : options[(index + 1)..] };
        }
        var online = Online(route);
        if (!AiContracts.IsImage(service) && (!state.Templates.TryGetValue(service, out var template) ||
            !AiContracts.ValidateTemplate(template.Template))) return new(route, online, "Ai.NoPrompt");
        if (route.Credential != null)
        {
            if (!online) return new(route, false, "Ai.ExecutorOffline");
            if (route.Alternatives.Length == 0 && state.Documents[route.Id].BackoffUntil > Now) return new(route, true, "Ai.Failure.Quota");
        }
        else if (!state.Workers.Any(w => SupportsWorker(w, route.Settings, false, Now)))
            return new(route, false, "Ai.WorkerUnavailable");
        return new(route, online, null);
    }

    private static string Label(AiProviderView r) => $"{r.Settings.Name} · {r.Settings.Model}";

    public async Task<AiDashboard?> DashboardAsync(CancellationToken token)
    {
        if (!await CanReadAsync(token)) return null;
        var state = await RouteStateAsync(await WorkersCoreAsync(token), token);
        var rates = await prices.ConfiguredAsync(token);
        var today = Now.Date;
        var minute = Now.AddMinutes(-1);
        var usage = await Attempts.AsNoTracking().Where(a => a.StartedUtc >= today || a.StartedUtc >= minute)
            .GroupBy(a => a.ProviderId)
            .Select(g => new { Id = g.Key, Daily = g.Count(a => a.StartedUtc >= today), Recent = g.Count(a => a.StartedUtc >= minute) })
            .ToDictionaryAsync(r => r.Id, token);
        var providers = state.Documents.Where(p => AiContracts.External(p.Value.Public.Kind)).Select(pair =>
        {
            var (id, doc) = pair;
            var slot = doc.Draft ?? doc.Live;
            var problem = CatalogProblem(id, doc, slot);
            return new GeminiView(id, doc.Public.Version, doc.Public.Name, doc.Public.Environment, doc.Project ?? "",
                doc.Public.DailyLimit, doc.Public.Active, doc.Live?.SavedUtc, doc.Draft?.SavedUtc, slot?.RefreshedUtc,
                problem != null, slot?.Models ?? [], slot?.Checks.Values.Concat(slot.BasicChecks.Values).OrderByDescending(c => c.AtUtc).Select(c => c with { Expired = c.AtUtc < Now.AddDays(-7) }).ToArray() ?? [], problem);
        }).ToArray();
        var routes = Services.Select(service =>
        {
            var (route, online, problem) = Decide(state, service);
            var automatic = Decide(state, service, automatic: true).Route;
            var choices = Choices(state, service, true).Select(r => new RouteChoice(Pin(r), Label(r), r.Credential.HasValue,
                r.Credential.HasValue && state.Documents[r.Id].Draft?.Version == r.Credential, state.Documents[r.Id].Public.Active)).ToArray();
            if (route != null && usage.TryGetValue(route.Id, out var used) &&
                (used.Daily >= route.Settings.DailyLimit || route.Credential.HasValue && used.Recent >= route.Settings.Policy.Rpm))
                problem ??= "Ai.Failure.Quota";
            var priced = rates.TryGetValue(service, out var trial);
            return new ServiceRoute(service, route is null ? null : Label(route), route?.Settings.Priority,
                state.Templates.GetValueOrDefault(service)?.Version, priced, trial, online, route?.Settings.Active == true, automatic == null ? null : Label(automatic),
                problem ?? (!online ? "Ai.WorkerUnavailable" : !priced ? "Billing.Unconfigured" : null),
                choices, state.Table.Pins.GetValueOrDefault(service, "auto"), state.Table.Previous?.GetValueOrDefault(service), route?.Id);
        }).ToArray();
        var validPrevious = state.Table.Previous != null && routes.All(r =>
            r.Previous is null or "off" or "auto" || Chain(r.Previous).All(v => r.Choices.Any(c => c.Value == v)));
        return new(environment.EnvironmentName, health.Online, state.Revision, providers, routes, validPrevious);
    }

    public Task<AiResult> ApplyAsync(string revision, RouteEdit[] changes, bool rollback, bool confirmed, CancellationToken token) =>
        WriteAsync<AiResult>(async () =>
        {
            if (await ManageAsync(token) is not { } actor) return new("Ai.Reverify");
            var state = await RouteStateAsync(await WorkersCoreAsync(token), token);
            if (state.Revision != revision || state.Documents.Count == 0) return new("Ai.Conflict");
            if (changes.Length is 0 or > 16 || changes.Any(c => !Enum.IsDefined(c.Service)) ||
                changes.Select(c => c.Service).Distinct().Count() != changes.Length) return new("Ai.InvalidSettings");
            if (rollback && (state.Table.Previous?.Count != changes.Length ||
                changes.Any(c => state.Table.Previous.GetValueOrDefault(c.Service) != c.Choice))) return new("Ai.Conflict");

            var previous = new Dictionary<BillingService, string>();
            var promotions = new HashSet<long>();
            foreach (var change in changes)
            {
                var (service, value) = change;
                var old = state.Table.Pins.GetValueOrDefault(service, "auto");
                if (old == value) return new("Ai.Conflict");
                previous[service] = old;
                if (value is not ("auto" or "off"))
                {
                    var chain = Chain(value);
                    var priority = value.StartsWith("priority|", StringComparison.Ordinal);
                    if (chain.Length is 0 or > 5 || value != (priority ? "priority|" : "") + string.Join('|', chain))
                        return new("Ai.RouteInvalid");
                    var distinct = new HashSet<long>();
                    foreach (var pin in chain)
                    {
                        var selected = Choices(state, service, true).SingleOrDefault(r => Pin(r) == pin);
                        if (selected is null) return new("Ai.TestRequired");
                        if (!distinct.Add(selected.Id) || chain.Length > 1 && !selected.Settings.AllowFallback)
                            return new("Ai.RouteInvalid");
                        if (selected.Credential.HasValue)
                        {
                            if (!confirmed) return new("Ai.FreeRequired", Field: "confirmed");
                            promotions.Add(selected.Id);
                        }
                    }
                }
                state.Table.Pins[service] = value;
            }

            var records = await Providers.OrderBy(r => r.Id).ToListAsync(token);
            foreach (var id in promotions)
            {
                var doc = state.Documents[id];
                var assigned = state.Table.Pins.SelectMany(p => Chain(p.Value).Select(v => (p.Key, Value: v))).Where(p => p.Value.StartsWith($"{id}/", StringComparison.Ordinal)).ToList();
                if (!doc.Public.Active && assigned.Any(p => !previous.ContainsKey(p.Key))) return new("Ai.RotateAll");
                if (doc.Draft != null && assigned.Any(p => p.Value.StartsWith($"{id}/{doc.Draft.Version:N}/", StringComparison.Ordinal)))
                {
                    if (assigned.Any(p => !p.Value.StartsWith($"{id}/{doc.Draft.Version:N}/", StringComparison.Ordinal)))
                        return new("Ai.RotateAll");
                    doc.Live = doc.Draft;
                    doc.Draft = null;
                }
                doc.Public = doc.Public with { Active = true, Model = doc.Public.Model == "" ? PinModel(assigned.First().Value) : doc.Public.Model };
            }
            foreach (var (id, doc) in state.Documents.Where(d => AiContracts.External(d.Value.Public.Kind)))
            {
                var assigned = state.Table.Pins.SelectMany(p => Chain(p.Value).Select(v => (p.Key, Value: v))).Where(p => p.Value.StartsWith($"{id}/", StringComparison.Ordinal)).ToArray();
                var services = assigned.Select(p => p.Key).Order().ToArray();
                if (!promotions.Contains(id) && doc.Public.Services.SequenceEqual(services)) continue;
                doc.Public = doc.Public with { Services = services };
                Save(records.Single(r => r.Id == id), doc);
            }
            foreach (var (service, choice) in changes)
            {
                if (choice == "off" || choice == "auto" && !rollback) continue;
                var result = Decide(state, service);
                if (result.Problem != null && !(choice == "auto" && result.Problem == "Ai.NoRoute")) return new(result.Problem);
                if (result.Route != null && !result.Online) return new("Ai.WorkerUnavailable");
            }
            state.Table.Previous = previous;
            var anchor = state.Documents[records[0].Id];
            anchor.Routing = state.Table;
            Save(records[0], anchor);
            Audit(actor, "AiProvider", records[0].Id, rollback ? "AiRoutesRolledBack" : "AiRoutesActivated");
            return new();
        }, token);
}
