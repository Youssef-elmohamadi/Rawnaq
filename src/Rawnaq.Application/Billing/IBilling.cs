using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;

namespace Rawnaq.Application.Billing;

public sealed record BillingResult(string? Error = null, long? Id = null, Guid? Reference = null, string? Field = null)
{
    public bool Succeeded => Error is null;
}
public sealed record WalletTotals(long Available, long Reserved, long Purchased, long Consumed, long Promotional, long Refunded);
public sealed record BillingAccess(bool Balance, bool History, bool Purchase, bool Consume);
public sealed record BillingQuery(string? Search = null, DateOnly? From = null, DateOnly? Through = null,
    CreditKind? Kind = null, PurchaseStatus? Status = null, int Page = 1, bool Oldest = false, long? Workspace = null);
public sealed record BillingPage<T>(IReadOnlyList<T> Items, int Page, int Pages, int Total);
public sealed record CreditEntry(Guid Reference, long Workspace, string WorkspaceName, CreditKind Kind, long Amount,
    long Before, long After, long ReservedBefore, long ReservedAfter, long? Project, Guid? Operation,
    long Actor, string ActorName, DateTime AtUtc, string Reason);
public sealed record ConsumptionLine(long Project, string Name, long Credits);
public sealed record TrialUsage(bool Eligible, int ReservedProducts, int UsedProducts, int ReservedImages, int UsedImages);
public sealed record WalletView(long Workspace, string Name, BillingAccess Access, WalletTotals? Totals, TrialUsage Trial);
public sealed record WorkspaceWallet(long Workspace, string Name, WalletTotals Totals);

public sealed record RateInput(string? ArabicName, string? EnglishName, PriceUnit Unit, long? Credits,
    decimal? ProviderCost, string? Currency, bool Active, bool Trial, DateTime EffectiveUtc, int ExpectedVersion);
public sealed record RateView(BillingService Service, int Version, RateInput Rate);
public sealed record PackageInput(string? ArabicName, string? EnglishName, string? ArabicDescription, string? EnglishDescription,
    long Credits, long Bonus, decimal Price, string? Currency, int Order, bool Active, bool Featured,
    DateTime? StartsUtc, DateTime? EndsUtc, Guid Version);
public sealed record CreditPackage(long Id, PackageInput Package);
public sealed record PaymentChannelInput(string? ArabicName, string? EnglishName, string? ArabicInstructions,
    string? EnglishInstructions, bool Active, Guid Version);
public sealed record PaymentChannel(long Id, PaymentChannelInput Settings);
public sealed record PurchaseView(long Id, long Workspace, string WorkspaceName, long Merchant, string MerchantName, Guid Reference,
    CreditPackage Package, PaymentChannel Channel, string PaymentReference, PurchaseStatus Status, bool HasReceipt,
    DateTime CreatedUtc, DateTime? DecidedUtc, string? Reason);
public sealed record PurchaseInput(long Package, Guid PackageVersion, long Channel, Guid ChannelVersion, string? PaymentReference, Guid Request);
public sealed record ReceiptInput(string Name, Stream Content);
public sealed record PaymentReceipt(Stream Content, string MediaType, string Name);

public sealed record QuoteRequest(IReadOnlyList<long> Products, bool Arabic, bool English, int Variations,
    bool UseTrial, IReadOnlyList<BillingService> Services);
public sealed record QuoteLine(BillingService Service, string ArabicName, string EnglishName, int Version, PriceUnit Unit,
    long Quantity, long UnitCredits, long Subtotal, long TrialDeduction);
public sealed record QuoteView(Guid Reference, long Project, Guid ProjectVersion, DateTime ExpiresUtc, DateTime? AcceptedUtc,
    QuoteRequest Selection, IReadOnlyList<QuoteLine> Lines, long Required, long? Available)
{
    public long? Remaining => Available.HasValue ? Math.Max(0, Available.Value - Required) : null;
    public long? Shortage => Available.HasValue ? Math.Max(0, Required - Available.Value) : null;
}
public sealed record QuoteResult(string? Error, QuoteView? Quote = null, IReadOnlyList<BillingService>? Missing = null);
public sealed record TrialTarget(long Product, long? Image);
public sealed record ReservedWork(Guid Quote, Guid Operation, long Workspace, long Project, long Credits,
    IReadOnlyList<TrialTarget> TrialTargets, DateTime ExpiresUtc, ReservationStatus State, QuoteRequest Selection,
    IReadOnlyList<QuoteLine> Rates, Enhancement Enhancements, StoreProfile Brand, StoreProfile Overrides);

public interface IPriceReadiness
{
    Task<Dictionary<BillingService, bool>> ConfiguredAsync(CancellationToken token);
}

public interface IMerchantBilling
{
    Task<WalletView?> WalletAsync(long workspace, CancellationToken token);
    Task<BillingPage<CreditEntry>?> HistoryAsync(long workspace, BillingQuery query, CancellationToken token);
    Task<BillingPage<ConsumptionLine>?> ConsumptionAsync(long workspace, BillingQuery query, CancellationToken token);
    Task<BillingPage<PurchaseView>?> PurchasesAsync(long workspace, BillingQuery query, CancellationToken token);
    Task<IReadOnlyList<CreditPackage>> PackagesAsync(long workspace, CancellationToken token);
    Task<IReadOnlyList<PaymentChannel>> ChannelsAsync(long workspace, CancellationToken token);
    Task<BillingResult> RequestAsync(long workspace, PurchaseInput input, ReceiptInput? receipt, CancellationToken token);
    Task<BillingResult> CancelAsync(long workspace, long purchase, CancellationToken token);
    Task<PaymentReceipt?> ReceiptAsync(long workspace, long purchase, CancellationToken token);
    Task<QuoteResult> EstimateAsync(long workspace, long project, QuoteRequest input, CancellationToken token);
    Task<QuoteResult> ReadQuoteAsync(long workspace, long project, Guid quote, CancellationToken token);
    Task<BillingResult> AcceptAsync(long workspace, long project, Guid quote, CancellationToken token);
}

public interface IFinanceAdministration
{
    Task<BillingPage<WorkspaceWallet>?> WalletsAsync(BillingQuery query, CancellationToken token);
    Task<BillingPage<CreditEntry>?> HistoryAsync(BillingQuery query, CancellationToken token);
    Task<BillingPage<PurchaseView>?> PurchasesAsync(BillingQuery query, CancellationToken token);
    Task<PurchaseView?> PurchaseAsync(long id, CancellationToken token);
    Task<PaymentReceipt?> ReceiptAsync(long id, CancellationToken token);
    Task<BillingResult> DecideAsync(long id, bool approve, string? reason, CancellationToken token);
    Task<BillingResult> AdjustAsync(long workspace, CreditKind kind, long credits, string? reason, Guid request, CancellationToken token);
    Task<IReadOnlyList<CreditPackage>?> PackagesAsync(CancellationToken token);
    Task<BillingResult> SavePackageAsync(long? id, PackageInput input, CancellationToken token);
    Task<IReadOnlyList<PaymentChannel>?> ChannelsAsync(CancellationToken token);
    Task<BillingResult> SaveChannelAsync(long? id, PaymentChannelInput input, CancellationToken token);
    Task<BillingPage<RateView>?> RatesAsync(BillingService? service, int page, CancellationToken token);
    Task<BillingResult> SaveRateAsync(BillingService service, RateInput input, CancellationToken token);
}

// Processing obtains this port from worker composition. No merchant or staff route invokes it.
public interface IProcessingCredits
{
    Task<BillingResult> ReserveAsync(long workspace, Guid quote, Guid operation, CancellationToken token);
    Task<ReservedWork?> ReadAsync(long workspace, Guid operation, CancellationToken token);
    Task<BillingResult> StartAsync(long workspace, Guid operation, CancellationToken token);
    Task<BillingResult> SettleAsync(long workspace, Guid operation, long successfulCredits, IReadOnlyList<TrialTarget> successfulTrial, CancellationToken token);
    Task<BillingResult> RefundAsync(long workspace, Guid operation, long credits, string reason, CancellationToken token);
    Task<int> ReleaseAbandonedAsync(CancellationToken token);
}
