using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Application.Processing;

public sealed record AiProviderSettings(string Name, AiProviderKind Kind, string Model, bool Active, BillingService[] Services,
    int Priority, bool AllowFallback, int TimeoutSeconds, int Retries, int Concurrency, int DailyLimit, string Environment,
    decimal? EstimatedCost, string? Currency, Guid Version)
{
    public ProviderPolicy Policy { get; init; } = new() { Rpm = AiContracts.External(Kind) ? 6 : 10000 };
}
public sealed record AiProviderView(long Id, AiProviderSettings Settings, Guid? Credential = null, string? ModelVersion = null)
{
    public AiProviderView[] Alternatives { get; init; } = [];
    public long? OfflinePrimary { get; init; }
}
public sealed record PromptView(long Id, BillingService Service, int Version, string Template, bool Active, DateTime CreatedUtc);
public sealed record WorkerSettings(string Name, bool Active, bool Images, bool Text, Guid Version);
public sealed record WorkerView(Guid Id, WorkerSettings Settings, DateTime? SeenUtc, string[] Models, bool ImageReady);
public sealed record WorkerCredentials(Guid Id, string Secret);
public sealed record WorkerHello(bool Images, string[] Models, string? ImageModel = null);
public sealed record WorkerPoll(Guid Request, DateTimeOffset SentUtc, WorkerHello Capabilities,
    long? Workspace = null, long? Project = null);
public sealed record WorkerClaim(Guid Operation, Guid Lease, DateTime UntilUtc, BillingService Service, AiProviderKind Kind,
    string Model, int TimeoutSeconds, string? Language, string? Instructions, string? Facts, AiImageOptions? Image);
public sealed record WorkerTicket(Guid Lease);
public sealed record WorkerCompletion(Guid Lease, string? Json, AiFailure Failure = AiFailure.None, int? InputTokens = null,
    int? OutputTokens = null, int? DurationMs = null, bool Image = false);
public sealed record AiImageOptions(int Size = 1200, int Padding = 80, AiImageFormat Format = AiImageFormat.Webp, int Quality = 88,
    string? Background = null, string? Dimensions = null, int Brightness = 0, int Contrast = 0,
    string? Style = null, string? EndColor = null, bool Reflection = false);
public sealed record AiResult(string? Error = null, Guid? Job = null, long? Id = null, string? Field = null)
{
    public bool Success => Error is null;
}
public sealed record AiTextOutput(string Text, string[] Keywords, string[] Warnings, string[] Missing, IReadOnlyDictionary<string, string>? Attributes = null);
public sealed record AiExecution(string? Json, AiFailure Failure, int? InputTokens, int? OutputTokens, int DurationMs, decimal? MeasuredUsd = null, byte[]? Image = null, GenerationDetails? Details = null);
public sealed record AiFile(Stream Stream, string MediaType);
public sealed record ProcessingOperationView(Guid Id, long? Product, BillingService Service, string? Language,
    AiOperationState State, AiFailure Error, bool HasImage, AiTextOutput? Text, int Attempts, string? ImageWarning = null,
    PlaygroundOperation? Playground = null);
public sealed record PlaygroundOperation(string Provider, string Model, string? Sample, int? DurationMs, int? InputTokens,
    int? OutputTokens, decimal? EstimatedCost, string? Currency, decimal? Measured = null, string? Response = null);
public sealed record ProcessingJobView(Guid Id, long? Workspace, long? Project, Guid? Quote, AiJobState State,
    DateTime CreatedUtc, int Pending, int Running, int Succeeded, int Failed, int Cancelled, long Credits,
    bool WorkerAvailable, bool CanManage, IReadOnlyList<ProcessingOperationView> Operations, int Page, int Pages);
public sealed record ProcessingUsage(long Provider, string Name, string Model, BillingService Service, int Attempts, int Failures,
    long? InputTokens, long? OutputTokens, int Images, long? DurationMs, long MerchantCredits, decimal? ProviderCost, string? Currency, AiCostKind CostKind, int Successes, double? AverageMs);
public sealed record ProcessingError(Guid Operation, Guid Job, long? Workspace, long? Project, long? Product, long Provider,
    string Model, BillingService Service, AiFailure Failure, DateTime AtUtc);
public sealed record PlaygroundInput(long[] Providers, BillingService Service, long? Prompt, string Language,
    string? Name, string? Description, string? Instructions, bool ApprovedSample, AiImageOptions? Image, string[]? Pins = null, bool Consent = false, int MaxOutput = 1024);
public sealed record PlaygroundReply(AiResult Result, IReadOnlyList<AiExecution> ExternalResults);
public sealed record ProcessingReadiness(bool Allowed, bool WorkerAvailable, string? Error, QuoteView? Quote, bool External = false, string? Recipients = null, string? ConsentRevision = null);

public interface IProcessingOrchestrator
{
    Task<ProcessingReadiness?> ReadinessAsync(long workspace, long project, Guid quote, CancellationToken token);
    Task<AiResult> StartPublicAsync(long workspace, long project, Guid quote, bool confirmed, CancellationToken token, string? consentRevision = null);
    Task<AiResult> StartAsync(long workspace, long project, Guid quote, CancellationToken token);
    Task<ProcessingJobView?> ReadAsync(long workspace, long project, Guid? job, int page, CancellationToken token);
    Task<AiResult> CancelAsync(long workspace, long project, Guid job, CancellationToken token);
    Task<AiResult> RetryAsync(long workspace, long project, Guid job, CancellationToken token);
    Task<AiFile?> ResultAsync(long workspace, long project, Guid operation, CancellationToken token);
}

public interface IProcessingQueue
{
    Task<bool> HeartbeatAsync(WorkerCredentials worker, WorkerHello hello, CancellationToken token);
    Task<(bool Authorized, WorkerClaim? Claim)> ClaimAsync(WorkerCredentials worker, WorkerPoll request, CancellationToken token);
    Task<bool> RenewAsync(WorkerCredentials worker, Guid operation, Guid lease, CancellationToken token);
    Task<AiFile?> AssetAsync(WorkerCredentials worker, Guid operation, Guid lease, CancellationToken token);
    Task<AiResult> ReportAsync(WorkerCredentials worker, Guid operation, WorkerCompletion result, Stream? image, CancellationToken token);
}

public interface IProcessingAdministration
{
    Task<IReadOnlyList<AiProviderView>?> ProvidersAsync(CancellationToken token);
    Task<AiResult> SaveProviderAsync(long? id, AiProviderSettings settings, CancellationToken token);
    Task<IReadOnlyList<PromptView>?> PromptsAsync(BillingService? service, int page, CancellationToken token);
    Task<AiResult> SavePromptAsync(BillingService service, string? template, int expectedVersion, CancellationToken token);
    Task<AiResult> ActivatePromptAsync(long version, CancellationToken token);
    Task<string?> PreviewPromptAsync(long? id, BillingService service, string language, CancellationToken token);
    Task<IReadOnlyList<WorkerView>?> WorkersAsync(CancellationToken token);
    Task<AiResult> SaveWorkerAsync(Guid? id, WorkerSettings settings, string? digest, CancellationToken token);
    Task<IReadOnlyList<ProcessingJobView>?> JobsAsync(int page, CancellationToken token);
    Task<ProcessingJobView?> JobAsync(Guid id, int page, CancellationToken token);
    Task<IReadOnlyList<ProcessingUsage>?> UsageAsync(CancellationToken token, long? provider = null);
    Task<IReadOnlyList<ProcessingError>?> ErrorsAsync(int page, CancellationToken token, long? provider = null);
    Task<PlaygroundReply> PlaygroundAsync(PlaygroundInput input, Stream? image, CancellationToken token);
    Task<AiFile?> PlaygroundImageAsync(Guid operation, CancellationToken token);
    Task<AiFile?> PlaygroundSourceAsync(Guid job, CancellationToken token);
}

public interface IProcessingMaintenance
{
    Task<int> CleanupAsync(CancellationToken token);
}

public interface ITextGenerationProvider
{
    AiProviderKind Kind { get; }
    Task<AiExecution> GenerateAsync(string model, string instructions, string facts, CancellationToken token);
}

public interface IImageProcessingProvider
{
    Task<string?> ProcessAsync(Stream source, Stream destination, BillingService service, AiImageOptions settings, CancellationToken token);
}
