using System.Text;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Infrastructure.Processing;

internal sealed partial class ProcessingService
{
    internal static decimal? Estimate(AiProviderSettings settings, int input, int output)
    {
        var p = settings.Policy.Prices.SingleOrDefault(r => r.Model == settings.Model);
        return p == null ? settings.EstimatedCost :
            decimal.Ceiling(p.Request * 1000000 + input * p.InputMillion + output * p.OutputMillion) / 1000000;
    }

    // Caller owns AiQueueGate until both the lease and reservation are durable.
    private async Task<bool> LimitedAsync(AiOperation op, ProviderDocument doc, CancellationToken token)
    {
        var snapshot = Read<AiSnapshot>(op.Snapshot);
        var s = doc.Public with { Model = op.Model };
        var policy = s.Policy;
        var now = Now;
        var day = now.Date;
        var month = day.AddDays(1 - day.Day);
        var minute = now.AddMinutes(-1);
        var attempts = Attempts.Where(a => a.ProviderId == op.ProviderId);
        if (doc.BackoffUntil > now || await attempts.CountAsync(a => a.StartedUtc >= day, token) >=
            Math.Min(snapshot.Provider.DailyLimit, s.DailyLimit) ||
            await attempts.CountAsync(a => a.StartedUtc >= minute, token) >= policy.Rpm) return true;
        var (tokens, cost) = Reserve(op, snapshot, s);
        if (policy.Tpm is int tpm && tokens + await attempts.Where(a => a.StartedUtc >= minute)
            .SumAsync(a => (long?)(a.ReservedTokens ?? (a.InputTokens ?? 0) + (a.OutputTokens ?? 0)), token) > tpm) return true;
        if (policy.DailyBudget == null && policy.MonthlyBudget == null) return false;
        if (cost is not > 0) return true;
        async Task<bool> Exceeds(DateTime from, decimal? limit) => limit.HasValue &&
            (await attempts.AnyAsync(a => a.StartedUtc >= from && (a.ProviderCost == null || a.Currency != s.Currency), token) ||
             (await attempts.Where(a => a.StartedUtc >= from).SumAsync(a => a.ProviderCost, token) ?? 0) + cost.Value > limit);
        return await Exceeds(day, policy.DailyBudget) || await Exceeds(month, policy.MonthlyBudget);
    }

    private static (int Tokens, decimal? Cost) Reserve(AiOperation row, AiSnapshot snapshot, AiProviderSettings settings)
    {
        var image = AiContracts.IsImage(row.Service);
        var input = image ? 8192 : 1024 + Encoding.UTF8.GetByteCount(row.Facts ?? "") * 2 +
            Encoding.UTF8.GetByteCount(snapshot.PromptTemplate ?? "");
        var output = image ? 8192 : snapshot.MaxOutput;
        return (input + output, Estimate(settings, input, output));
    }

    private static void ReserveAttempt(AiAttempt attempt, AiOperation row, AiProviderSettings settings)
    {
        var snapshot = Read<AiSnapshot>(row.Snapshot);
        var priced = settings with { Model = row.Model };
        var (tokens, cost) = Reserve(row, snapshot, priced);
        attempt.Model = row.Model;
        attempt.ReservedTokens = tokens;
        attempt.Images = AiContracts.IsImage(row.Service) ? 1 : 0;
        attempt.Currency = priced.Currency;
        attempt.ProviderCost = attempt.EstimatedCost = cost;
        attempt.CostKind = cost.HasValue ? AiCostKind.Estimated : AiCostKind.Unknown;
        row.Snapshot = Json(snapshot with { Provider = snapshot.Provider with
            { EstimatedCost = priced.EstimatedCost, Currency = priced.Currency, Policy = priced.Policy with
                { Prices = priced.Policy.Prices.Where(r => r.Model == row.Model).ToArray() } } });
    }

    private static void SettleMeter(AiAttempt attempt, AiSnapshot snapshot, decimal? usd = null)
    {
        if (attempt.InputTokens is int input && attempt.OutputTokens is int output)
        {
            var generated = output + (snapshot.Diagnostics?.Thinking ?? 0);
            attempt.ReservedTokens = Math.Max(input + generated, snapshot.Diagnostics?.Total ?? 0);
            attempt.ProviderCost = attempt.EstimatedCost = Estimate(snapshot.Provider, input, generated);
        }
        if (usd is { } amount)
        {
            attempt.ProviderCost = decimal.Ceiling(amount * 1000000) / 1000000;
            attempt.Currency = "USD";
            attempt.CostKind = AiCostKind.Measured;
        }
    }

    public async Task<ProviderReport?> ReportAsync(long? id, int page, DateTime? day, bool month, CancellationToken token)
    {
        if (!await CanReadAsync(token)) return null;
        var today = Now.Date;
        var start = (day ?? today).Date;
        if (start.Year is < 2000 or > 9998) start = today;
        if (month) start = start.AddDays(1 - start.Day);
        var end = month ? start.AddMonths(1) : start.AddDays(1);
        var from = today.AddDays(1 - today.Day);
        var counters = await Attempts.AsNoTracking().GroupBy(a => a.ProviderId)
            .Select(g => new { Id = g.Key, Today = g.Count(a => a.StartedUtc >= today),
                Success = g.Max(a => a.Error == AiFailure.None ? a.EndedUtc : null),
                Failure = g.Max(a => a.Error != AiFailure.None ? a.EndedUtc : null),
                Cost = g.Sum(a => a.StartedUtc >= from ? a.ProviderCost : null),
                Known = g.Count(a => a.StartedUtc >= from && a.ProviderCost != null) })
            .ToDictionaryAsync(g => g.Id, token);
        var providers = (await Providers.AsNoTracking().ToListAsync(token)).Select(r =>
        {
            var doc = Document(r);
            var c = counters.GetValueOrDefault(r.Id);
            return new ProviderSummary(r.Id, c?.Today ?? 0, c?.Success, c?.Failure, c?.Known > 0 ? c.Cost : null,
                doc.RefreshStarted, doc.Connection);
        }).ToArray();
        var rows = await (from a in Attempts.AsNoTracking() join o in Operations on a.OperationId equals o.Id
            where (!id.HasValue || a.ProviderId == id) && a.StartedUtc >= start && a.StartedUtc < end
            orderby a.StartedUtc descending, a.Id
            select new RequestMeter(a.Id, a.ProviderId, a.Model ?? o.Model, o.Service, o.AccountId, o.ProjectId, a.StartedUtc,
                a.EndedUtc, a.Error, a.InputTokens, a.OutputTokens, a.Images, a.DurationMs, a.EstimatedCost ??
                (a.CostKind == AiCostKind.Estimated ? a.ProviderCost : null),
                a.CostKind == AiCostKind.Measured ? a.ProviderCost : null, a.Currency)).Skip(Skip(page)).Take(PageSize + 1).ToArrayAsync(token);
        return new(providers, rows.Take(PageSize).ToArray(), rows.Length > PageSize);
    }
}
