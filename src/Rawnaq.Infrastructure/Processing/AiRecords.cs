using Rawnaq.Application.Processing;
using Rawnaq.Application.Billing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Infrastructure.Processing;

internal sealed class AiGate { public int Id { get; set; } }

internal sealed class AiProviderRecord
{
    public long Id { get; set; }
    public Guid Version { get; set; }
    public string Settings { get; set; } = "";
}

internal sealed class AiPromptRecord
{
    public long Id { get; set; }
    public BillingService Service { get; set; }
    public int Version { get; set; }
    public string Template { get; set; } = "";
    public bool Active { get; set; }
    public long ActorId { get; set; }
    public DateTime CreatedUtc { get; set; }
}

internal sealed class AiWorkerRecord
{
    public Guid Id { get; set; }
    public Guid Version { get; set; }
    public bool Active { get; set; }
    public bool Images { get; set; }
    public bool Text { get; set; }
    public string Name { get; set; } = "";
    public string SecretHash { get; set; } = "";
    public string Models { get; set; } = "[]";
    public bool ImageReady { get; set; }
    public DateTime? SeenUtc { get; set; }
}

internal sealed class AiJob
{
    public Guid Id { get; set; }
    public long? AccountId { get; set; }
    public long? ProjectId { get; set; }
    public long ActorId { get; set; }
    public Guid? Quote { get; set; }
    public string ChargePlan { get; set; } = "[]";
    public AiJobState State { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? EndedUtc { get; set; }
    public long Credits { get; set; }
    public string? SampleImageKey { get; set; }
}

internal sealed class AiOperation
{
    public Guid Id { get; set; }
    public Guid JobId { get; set; }
    public long? AccountId { get; set; }
    public long? ProjectId { get; set; }
    public long? ProductId { get; set; }
    public long? ImageId { get; set; }
    public long ProviderId { get; set; }
    public AiProviderKind Kind { get; set; }
    public string Model { get; set; } = "";
    public BillingService Service { get; set; }
    public long? PromptId { get; set; }
    public string Snapshot { get; set; } = "";
    public string? Facts { get; set; }
    public string? Language { get; set; }
    public string? ResultJson { get; set; }
    public string? ResultKey { get; set; }
    public string? ResultType { get; set; }
    public AiOperationState State { get; set; }
    public DateTime AvailableUtc { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public Guid? WorkerId { get; set; }
    public int Attempts { get; set; }
    public AiFailure Error { get; set; }
    public string? ImageWarning { get; set; }
}

internal sealed class AiAttempt
{
    public string? Model { get; set; }
    public decimal? EstimatedCost { get; set; }
    public int? ReservedTokens { get; set; }
    public Guid Id { get; set; }
    public Guid OperationId { get; set; }
    public Guid? WorkerId { get; set; }
    public Guid? ClaimRequest { get; set; }
    public long ProviderId { get; set; }
    public long ActorId { get; set; }
    public DateTime StartedUtc { get; set; }
    public DateTime? EndedUtc { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public int? DurationMs { get; set; }
    public int Images { get; set; }
    public AiFailure Error { get; set; }
    public decimal? ProviderCost { get; set; }
    public string? Currency { get; set; }
    public AiCostKind CostKind { get; set; }
    public long MerchantCredits { get; set; }
}
internal sealed class AiAssetNotice
{
    public Guid JobId { get; set; }
    public int Days { get; set; }
    public long RecipientId { get; set; }
    public DateTime? SentUtc { get; set; }
}
internal sealed record AiSnapshot(AiProviderSettings Provider, string? PromptTemplate, AiImageOptions? Image,
    Guid? Credential = null, string? ModelVersion = null, AiProviderView[]? Alternatives = null,
    int MaxOutput = 2048, bool Playground = false, int RouteStart = 0, string? SafeResponse = null, bool Basic = false, GenerationDetails? Diagnostics = null);
internal sealed record AiCharge(long Credits, Guid[] Operations, TrialTarget[] Trial);
