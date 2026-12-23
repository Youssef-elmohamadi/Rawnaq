using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Application.Processing;

public sealed record CatalogModel(string Id, bool Candidate, string? Version = null, bool? Thinking = null, int? OutputLimit = null);
public sealed record GenerationDetails(int? HttpStatus = null, string? Code = null, string? Finish = null,
    int? Thinking = null, int? Total = null, bool Basic = false, Guid? Correlation = null);

public sealed record ModelCheck(string Model, DateTime AtUtc, AiFailure Outcome, int DurationMs,
    int? InputTokens, int? OutputTokens, string? Preview, bool Expired = false, bool Image = false, GenerationDetails? Details = null);
public sealed record GeminiView(long Id, Guid Version, string Name, string Environment, string Project,
    int DailyLimit, bool Active, DateTime? RotatedUtc, DateTime? DraftUtc, DateTime? RefreshedUtc,
    bool Stale, CatalogModel[] Catalog, ModelCheck[] Checks, string? Problem);
public sealed record RouteChoice(string Value, string Label, bool External, bool Replacement = false, bool Active = true);
public sealed record ServiceRoute(BillingService Service, string? Effective, int? Priority, int? Prompt,
    bool Priced, bool Trial, bool Online, bool Enabled, string? Automatic, string? Problem, RouteChoice[] Choices, string Selection, string? Previous, long? EffectiveProvider = null);
public sealed record AiDashboard(string Environment, bool ExecutorOnline, string Revision, GeminiView[] Providers,
    ServiceRoute[] Routes, bool CanRollBack);
public sealed record RouteEdit(BillingService Service, string Choice);

public interface IAiDashboard
{
    Task<AiResult> ConfigureAsync(long? id, AiProviderSettings settings, string? project, string? key, bool confirmed, CancellationToken token);
    Task<AiResult> ManualAsync(long id, Guid version, string model, CancellationToken token);
    Task<AiResult> TestBasicAsync(long id, Guid version, string model, bool confirmed, CancellationToken token);
    Task<AiResult> TestImageAsync(long id, Guid version, string model, bool confirmed, CancellationToken token);
    Task<ProviderReport?> ReportAsync(long? id, int page, DateTime? day, bool month, CancellationToken token);
    Task<AiDashboard?> DashboardAsync(CancellationToken token);
    Task<AiResult> SaveGeminiAsync(long? id, Guid version, string? name, string? project, string? environment,
        int dailyLimit, string? key, bool confirmed, CancellationToken token);
    Task<AiResult> CredentialAsync(long id, Guid version, string action, CancellationToken token);
    Task<AiResult> RefreshAsync(long id, Guid version, CancellationToken token);
    Task<AiResult> TestAsync(long id, Guid version, string? model, bool confirmed, CancellationToken token);
    Task<AiResult> ApplyAsync(string revision, RouteEdit[] changes, bool rollback, bool confirmed, CancellationToken token);
}
