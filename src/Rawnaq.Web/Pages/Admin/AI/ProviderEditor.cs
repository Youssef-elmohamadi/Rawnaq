using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Web.Pages.Admin.AI;

public sealed partial class IndexModel
{
    public async Task<IActionResult> OnPostManualAsync(long id, Guid version, string? model, CancellationToken token)
    {
        if (!await MayConfigureAsync(token)) return Forbid();
        return await CompleteAsync("models", model != null && ModelState.IsValid
            ? await dashboard.ManualAsync(id, version, model, token) : new("Ai.InvalidSettings"), "", id, null, null, token);
    }

    public async Task<IActionResult> OnPostConfigureAsync(long? id, Guid version, [FromForm] AiProviderKind kind,
        [FromForm] string? displayName, [FromForm] string? project, [FromForm] string? target, [FromForm] string? baseUrl,
        [FromForm] string? organization, [FromForm] string? model, [FromForm] BillingService[] services,
        [FromForm] int priority, [FromForm] bool fallback, [FromForm] int timeout, [FromForm] int retries,
        [FromForm] int concurrency, [FromForm] int dailyLimit, [FromForm] int rpm, [FromForm] int? tpm,
        [FromForm] string? currency, [FromForm] bool active, [FromForm] bool confirmed, [FromForm] string? rates,
        CancellationToken token)
    {
        if (!await MayConfigureAsync(token)) return Forbid();
        if (!await platform.IsRecentlyVerifiedAsync(token))
            return await CompleteAsync("providers", new("Ai.Reverify"), "", id, null, null, token);
        var form = await Request.ReadFormAsync(token);
        var keys = form["credential"];
        foreach (var field in ModelState.Keys.ToArray())
            if (keys.Any(k => !string.IsNullOrEmpty(k) && ModelState[field]?.AttemptedValue?.Contains(k, StringComparison.OrdinalIgnoreCase) == true))
            {
                ModelState.Remove(field);
                ModelState.AddModelError("", text["Ai.InvalidSettings"]);
            }
        decimal? Number(string field, string? value, bool required = false)
        {
            if (!required && string.IsNullOrWhiteSpace(value)) return null;
            if (decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result)) return result;
            ModelState.AddModelError(field, text["Ai.InvalidSettings"]);
            return null;
        }
        var prices = new List<ModelPrice>();
        if (rates?.Length > 20000) ModelState.AddModelError("rates", text["Ai.InvalidSettings"]);
        else foreach (var line in (rates ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split(',', StringSplitOptions.TrimEntries);
            if (fields.Length != 4) { ModelState.AddModelError("rates", text["Ai.RateHelp"]); break; }
            prices.Add(new(fields[0], Number("rates", fields[1], true) ?? 0, Number("rates", fields[2], true) ?? 0,
                Number("rates", fields[3], true) ?? 0));
        }
        var remote = AiContracts.External(kind);
        var settings = new AiProviderSettings(displayName ?? "", kind, model?.Trim() ?? "", !remote && active,
            services ?? [], priority, fallback, timeout, retries, concurrency, dailyLimit, target ?? "",
            Number("cost", form["cost"]), currency?.ToUpperInvariant(), version)
        {
            Policy = new()
            {
                BaseUrl = kind == AiProviderKind.Custom ? baseUrl?.TrimEnd('/') : null,
                Organization = kind == AiProviderKind.OpenAI ? organization : null,
                Rpm = rpm, Tpm = tpm, DailyBudget = Number("daily", form["daily"]),
                MonthlyBudget = Number("monthly", form["monthly"]), Prices = [..prices]
            }
        };
        var outcome = ModelState.IsValid && keys.Count <= 1 && Enum.IsDefined(kind)
            ? await dashboard.ConfigureAsync(id, settings, project, keys.FirstOrDefault(), confirmed, token)
            : new AiResult("Ai.InvalidSettings");
        return await CompleteAsync("providers", outcome, "", id, null, null, token);
    }
}
