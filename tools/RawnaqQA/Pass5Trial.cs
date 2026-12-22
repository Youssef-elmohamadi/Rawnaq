using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using static RawnaqQA.Launcher;

namespace RawnaqQA;

internal sealed partial class Scenario
{
    private Guid trialQuote;
    private readonly Guid trialOperation = Guid.NewGuid();

    private async Task PrepareTrialCheckAsync()
    {
        await MerchantAsync(Second, async billing =>
        {
            Stage = "R13 eligible owner in two scopes";
            var start = await BalanceAsync(billing, trial.Workspace);
            async Task Usage(TrialUsage expected)
            {
                foreach (var workspace in new[] { trial.Workspace, other.Workspace })
                    Require((await billing.WalletAsync(workspace, default))!.Trial == expected);
            }
            var unused = new TrialUsage(true, 0, 0, 0, 0);
            await Usage(unused);
            const BillingService service = BillingService.BackgroundRemoval;
            Stage = "R13 fourth image and fourth product";
            var one = await EstimateAsync(billing, excess with { Products = [excess.Products[0]] }, service);
            Require(one.Required == 2 && one.Lines.Single() is { Quantity: 4, TrialDeduction: 6 });
            var four = await EstimateAsync(billing, excess, service, accept: verifyAdmin);
            Require(four.Required == 14 && four.Lines.Single() is { Quantity: 16, TrialDeduction: 18 });
            var annex = await EstimateAsync(billing, other, service, accept: verifyAdmin);
            Require(annex.Required == 0 && annex.Lines.Single().TrialDeduction == 18);
            var exact = await EstimateAsync(billing, trial, service, accept: true);
            Require(exact.Required == 0 && exact.Lines.Single() is { Quantity: 9, TrialDeduction: 18 });
            trialQuote = exact.Reference;
            await Usage(unused);
            if (!verifyAdmin) return;

            Stage = "R13 failed work releases 14 credits and all trial holds";
            var failed = Guid.NewGuid();
            await using var scope = services.CreateAsyncScope();
            var worker = scope.ServiceProvider.GetRequiredService<IProcessingCredits>();
            var id = trial.Workspace;
            Require((await worker.ReserveAsync(id, four.Reference, failed, default)).Succeeded);
            var hold = (await worker.ReadAsync(id, failed, default))!;
            CheckTargets(hold.TrialTargets);
            await Usage(new(true, 3, 0, 9, 0));
            Require((await BalanceAsync(billing, id)).Reserved == start.Reserved + 14);
            Require((await worker.ReserveAsync(other.Workspace, annex.Reference, Guid.NewGuid(), default)).Error == "Billing.TrialChanged");
            Require((await worker.StartAsync(id, failed, default)).Succeeded);
            Require((await worker.SettleAsync(id, failed, 0, [], default)).Succeeded);
            await Usage(unused);
            Require(await BalanceAsync(billing, id) == start);
            await SettleTrialAsync();
            Stage = "R13 exhausted in both scopes";
            await Usage(new(true, 0, 3, 0, 9));
            Require(await BalanceAsync(billing, id) == start);
            Require((await worker.ReserveAsync(other.Workspace, annex.Reference, Guid.NewGuid(), default)).Error == "Billing.TrialChanged");
            var after = await EstimateAsync(billing, other, service);
            Require(after.Required == 18 && after.Lines.Single().TrialDeduction == 0);
            var entries = (await billing.HistoryAsync(id, new(Search: trialOperation.ToString()), default))!.Items;
            Require(entries.Count(e => e.Kind == CreditKind.TrialGrant) == 1 &&
                entries.Count(e => e.Kind == CreditKind.ReservationRelease) == 1 && entries.All(e => e.Amount == 0));
            Console.WriteLine("R13 3 products, 3 images each, 9 overall, excess 14, failed release, replay and cross-workspace cap passed.");
        });
    }

    private static void CheckTargets(IReadOnlyList<TrialTarget> targets)
    {
        var groups = targets.GroupBy(t => t.Product).ToArray();
        Require(groups.Length == 3 && targets.Count == 12 && targets.Distinct().Count() == 12 &&
            groups.All(group => group.Count(t => t.Image.HasValue) == 3 && group.Count(t => !t.Image.HasValue) == 1));
    }

    // Simulate only the worker's completion signal. No job, network provider or wallet writes here.
    public async Task SettleTrialAsync()
    {
        Stage = "R13 dedicated zero-credit settlement";
        Require(fixtures != null && trialQuote != Guid.Empty);
        await using var scope = services.CreateAsyncScope();
        var worker = scope.ServiceProvider.GetRequiredService<IProcessingCredits>();
        var id = trial.Workspace;
        Require((await worker.ReserveAsync(id, trialQuote, trialOperation, default)).Succeeded);
        var work = (await worker.ReadAsync(id, trialOperation, default))!;
        Require(work.Credits == 0 && work.Project == trial.Project && work.Quote == trialQuote);
        CheckTargets(work.TrialTargets);
        Require((await worker.StartAsync(id, trialOperation, default)).Succeeded);
        var done = await worker.SettleAsync(id, trialOperation, 0, work.TrialTargets, default);
        Require(done.Succeeded && done.Id.HasValue);
        if (verifyAdmin)
        {
            var replay = await worker.SettleAsync(id, trialOperation, 0, work.TrialTargets, default);
            Require(replay.Succeeded && done.Id == replay.Id);
            Require((await worker.SettleAsync(id, trialOperation, 0, [], default)).Error == "Billing.Conflict");
        }
        Require((await worker.ReadAsync(id, trialOperation, default))?.State == ReservationStatus.Settled);
    }
}
