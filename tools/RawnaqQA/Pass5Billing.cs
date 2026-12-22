using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Accounts;
using Rawnaq.Domain.Billing;
using Rawnaq.Web.Presentation;
using static RawnaqQA.Launcher;

namespace RawnaqQA;

internal sealed partial class Scenario
{
    private static async Task ConfigurePass5Async(IFinanceAdministration finance)
    {
        Stage = "R05 isolated manual channel";
        Require((await finance.SaveChannelAsync(null, new("اختبار محلي", "QA manual only",
            "اختبار محلي فقط. لا تحوّل أي أموال.", "Offline fixture only. Do not transfer funds.", true, default), default)).Succeeded);
        Stage = "R05 synthetic package";
        Require((await finance.SavePackageAsync(null, new("اختبار 100", "QA 100", null, null, 100, 0,
            10m, "EGP", 1, true, false, null, null, default), default)).Succeeded);
        var now = DateTime.UtcNow;
        var seeded = (await finance.RatesAsync(null, 1, default))!.Items;
        Require(seeded.Count == 16 && seeded.All(row => row.Version == 1 && row.Rate.Credits == null));
        foreach (var (service, amount, unit, trialEnabled, start) in new[]
        {
            (BillingService.ProductTitle, 10, PriceUnit.Product, false, now.AddHours(-1)),
            (BillingService.BackgroundRemoval, 2, PriceUnit.Image, true, now.AddHours(-1)),
            (BillingService.ShortDescription, 0, PriceUnit.Product, false, now.AddHours(-1)),
            (BillingService.LongDescription, 5, PriceUnit.Product, false, now.AddDays(30))
        })
        {
            Stage = "R05 rate " + service;
            var initial = seeded.Single(r => r.Service == service);
            Require((await finance.SaveRateAsync(service, initial.Rate with { Active = true, Unit = unit, Credits = amount,
                Trial = trialEnabled, EffectiveUtc = start, Currency = "EGP" }, default)).Succeeded);
        }
        var rows = (await finance.RatesAsync(null, 1, default))!.Items;
        string Status(BillingService service) => RateDisplay.From(rows.Single(r => r.Service == service), now).StatusKey;
        Require(Status(BillingService.ProductTitle) == "Billing.Active" && Status(BillingService.ShortDescription) == "Billing.Free" &&
            Status(BillingService.LongDescription) == "Billing.Scheduled" && Status(BillingService.Translation) == "Billing.Unconfigured");
        Require(rows.Count(r => RateDisplay.From(r, now).EffectiveUtc == null) == 12);
        Console.WriteLine("R05 active, free, scheduled, 12 unconfigured rates verified.");
    }

    private Task MerchantAsync(string email, Func<IMerchantBilling, Task> action) =>
        AsMerchantAsync(email, pickup.Read("Password", email), provider => action(provider.GetRequiredService<IMerchantBilling>()));

    private static async Task<QuoteView> EstimateAsync(IMerchantBilling billing, Sample sample, BillingService service,
        bool accept = false)
    {
        var estimate = await billing.EstimateAsync(sample.Workspace, sample.Project,
            new(sample.Products, true, false, 1, true, [service]), default);
        Require(estimate.Error == null && estimate.Quote != null);
        var quote = estimate.Quote!;
        if (accept) Require((await billing.AcceptAsync(sample.Workspace, sample.Project, quote.Reference, default)).Succeeded);
        return quote;
    }

    private static async Task<WalletTotals> BalanceAsync(IMerchantBilling billing, long workspace) =>
        (await billing.WalletAsync(workspace, default))!.Totals!;

    private async Task ReverifyAsync(IServiceProvider provider, string email)
    {
        Stage = "financial reauthentication";
        await NextCodeWindowAsync();
        Require(await provider.GetRequiredService<IPlatformStaffAccess>().ReauthenticateFinanceAsync(
            pickup.Read("Password", email), Code(email), default) == PlatformAccessResult.Success);
    }

    private async Task CheckPass5Async(long atlas)
    {
        await MerchantAsync(First, async billing =>
        {
            Stage = "R09 clean authorized buyer";
            var wallet = (await billing.WalletAsync(atlas, default))!;
            Require(wallet.Access.Purchase && wallet.Totals is { Available: 110, Reserved: 0 });
            Require((await billing.PurchasesAsync(atlas, new(), default))!.Total == 0);
            Require((await billing.PackagesAsync(atlas, default)).Single().Package is { Credits: 100, Bonus: 0 });
            Require((await billing.ChannelsAsync(atlas, default)).Count == 1);
        });
        if (verifyAdmin) await VerifyPurchasesAsync(atlas);

        var manager = Address(MerchantRole.Manager);
        QuoteView? accepted = null;
        WalletTotals? before = null;
        await MerchantAsync(manager, async billing =>
        {
            Stage = "R11 non-owner quote";
            var wallet = (await billing.WalletAsync(atlas, default))!;
            Require(!wallet.Trial.Eligible && wallet.Access.Consume);
            before = wallet.Totals;
            accepted = await EstimateAsync(billing, original, BillingService.ProductTitle, accept: verifyAdmin);
            Require(accepted.Required == 20 && accepted.Lines.Single() is { Quantity: 2, UnitCredits: 10, TrialDeduction: 0 });
            Require(await BalanceAsync(billing, atlas) == before);
            if (!verifyAdmin) Require((await EstimateAsync(billing, comparison, BillingService.ProductTitle)).Required == 20);
        });
        if (verifyAdmin)
        {
            await AsStaffAsync(Staff, async provider =>
            {
                await ReverifyAsync(provider, Staff);
                Stage = "R12 activate new price";
                var finance = provider.GetRequiredService<IFinanceAdministration>();
                var latest = (await finance.RatesAsync(BillingService.ProductTitle, 1, default))!.Items.First();
                Require(latest.Rate.Credits == 10 && (await finance.SaveRateAsync(latest.Service,
                    latest.Rate with { Credits = 15, EffectiveUtc = DateTime.UtcNow }, default)).Succeeded);
            }, setup: false);
            await MerchantAsync(manager, async billing =>
            {
                Stage = "R12 accepted snapshot";
                var old = (await billing.ReadQuoteAsync(atlas, original.Project, accepted!.Reference, default)).Quote!;
                var current = await EstimateAsync(billing, comparison, BillingService.ProductTitle);
                Require(old.AcceptedUtc.HasValue && old.Required == 20 && old.Lines.Single().UnitCredits == 10);
                Require(current.Required == 30 && current.Lines.Single() is { UnitCredits: 15, Quantity: 2 });
                Require(await BalanceAsync(billing, atlas) == before);
                Console.WriteLine("R11-R12 accepted 20, new 30, no balance, reservation or consumption change.");
            });
        }
        await PrepareTrialCheckAsync();
    }

    private async Task VerifyPurchasesAsync(long workspace)
    {
        var approval = Guid.NewGuid();
        var rejection = Guid.NewGuid();
        long first = 0, second = 0;
        WalletTotals starting = null!;
        await MerchantAsync(First, async billing =>
        {
            Stage = "R09 pending purchases";
            starting = await BalanceAsync(billing, workspace);
            var package = (await billing.PackagesAsync(workspace, default)).Single();
            var channel = (await billing.ChannelsAsync(workspace, default)).Single();
            async Task<long> Submit(Guid key)
            {
                var request = new PurchaseInput(package.Id, package.Package.Version, channel.Id,
                    channel.Settings.Version, "QA-" + key.ToString("N"), key);
                using var file = File.OpenRead(Path.Combine(fixtures!, "receipt.png"));
                var result = await billing.RequestAsync(workspace, request, new("receipt.png", file), default);
                Require(result.Succeeded && result.Reference == key && result.Id.HasValue);
                Require((await billing.RequestAsync(workspace, request, null, default)).Id == result.Id);
                Require(await BalanceAsync(billing, workspace) == starting);
                Require((await billing.HistoryAsync(workspace, new(Search: key.ToString()), default))!.Total == 0);
                return result.Id!.Value;
            }
            first = await Submit(approval);
            var pending = (await billing.PurchasesAsync(workspace, new(), default))!.Items.Single();
            Require(pending.Reference == approval && pending.Status == PurchaseStatus.Pending && pending.HasReceipt);
            second = await Submit(rejection);
            Require(first != second);
        });

        await NextCodeWindowAsync();
        await AsStaffAsync(Finance, provider => ReverifyAsync(provider, Finance), setup: false, concurrentCheck: async cookies =>
        {
            Stage = "R10 concurrent decisions";
            // Independent authenticated request contexts and EF scopes, released at the same barrier.
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var count = 0;
            Task Approve() => WithTicketAsync(cookies, async provider =>
            {
                if (Interlocked.Increment(ref count) == 2) ready.SetResult();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
                var result = await provider.GetRequiredService<IFinanceAdministration>().DecideAsync(first, true, "QA approval", default);
                Require(result.Succeeded && result.Reference == approval);
            }, signOut: false);
            await Task.WhenAll(Approve(), Approve());
            await WithTicketAsync(cookies, async provider =>
            {
                Stage = "R10 replay and separate rejection";
                var finance = provider.GetRequiredService<IFinanceAdministration>();
                Require((await finance.DecideAsync(first, true, "QA replay", default)).Reference == approval);
                Require((await finance.DecideAsync(second, false, "Offline rejection", default)).Reference == rejection);
            });
        });
        await MerchantAsync(First, async billing =>
        {
            Stage = "R10 balance and transaction reconciliation";
            var final = await BalanceAsync(billing, workspace);
            Require(final == starting with { Available = starting.Available + 100, Purchased = starting.Purchased + 100 });
            var rows = (await billing.PurchasesAsync(workspace, new(), default))!.Items;
            Require(rows.Count == 2 && rows.Single(p => p.Reference == approval).Status == PurchaseStatus.Approved &&
                rows.Single(p => p.Reference == rejection).Status == PurchaseStatus.Rejected);
            var award = (await billing.HistoryAsync(workspace, new(Search: approval.ToString()), default))!.Items.Single();
            Require(award is { Amount: 100, Kind: CreditKind.Purchase } && award.Operation == approval &&
                award.Before == starting.Available && award.After == final.Available);
            Require((await billing.HistoryAsync(workspace, new(Search: rejection.ToString()), default))!.Total == 0);
            Console.WriteLine($"R09-R10 pending {starting.Available}, concurrent approval {final.Available}, one award, rejection zero.");
        });
    }
}
