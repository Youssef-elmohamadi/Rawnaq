using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Application.Processing;
using Rawnaq.Application.Storage;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;
using Rawnaq.Domain.Projects;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Infrastructure.Projects;

namespace Rawnaq.Infrastructure.Processing;

internal sealed partial class ProcessingService(RawnaqDbContext database, MerchantTeam team, PlatformStaffAccess staff,
    ProcessingCatalog catalog, IMerchantBilling billing, IProcessingCredits credits, IFileStorage storage,
    IHostEnvironment environment, IConfiguration config, TimeProvider clock, GeminiAdapter gemini, ProviderGateway gateway, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider protection,
    IPriceReadiness prices, GeminiHealth health, ProcessingRetentionNotices retention) :
    IProcessingOrchestrator, IProcessingQueue, IProcessingAdministration, IProcessingMaintenance, IAiDashboard
{
    private const int PageSize = 24;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private int Limit => Math.Clamp(config.GetValue("AI:MaxOperations", 500), 1, 2500);
    private DbSet<AiJob> Jobs => database.Set<AiJob>();
    private DbSet<AiOperation> Operations => database.Set<AiOperation>();
    private DbSet<AiProviderRecord> Providers => database.Set<AiProviderRecord>();
    private DbSet<AiPromptRecord> Prompts => database.Set<AiPromptRecord>();
    private DbSet<AiWorkerRecord> Workers => database.Set<AiWorkerRecord>();
    private DbSet<AiAttempt> Attempts => database.Set<AiAttempt>();

    private static string Json<T>(T data) => JsonSerializer.Serialize(data);
    private static T Read<T>(string data) => JsonSerializer.Deserialize<T>(data)!;
    private static string Key() => "ai-" + Guid.NewGuid().ToString("N");
    private IQueryable<AiOperation> Work(Guid job) => Operations.Where(row => row.JobId == job);
    private IQueryable<AiJob> ProjectJobs(long workspace, long project) =>
        Jobs.Where(row => row.AccountId == workspace && row.ProjectId == project && row.Quote != null);

    private async Task<T> WriteAsync<T>(Func<Task<T>> write, CancellationToken token)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await database.Database.ExecuteSqlRawAsync("SELECT Id FROM AiQueueGate WHERE Id = 1 FOR UPDATE", token);
        var result = await write();
        if (result is AiResult { Success: false })
        {
            database.ChangeTracker.Clear();
            return result;
        }
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return result;
    }

    private async Task<long?> MerchantAsync(long workspace, MerchantPermission permission, CancellationToken token)
    {
        if (await team.ReadIdentityAsync(token) is not { } actor || !await team.AllowsAsync(workspace, permission, token)) return null;
        if (permission == MerchantPermission.Consume && !await AllowedAsync(workspace, actor, token)) return null;
        return actor;
    }

    private async Task<bool> AllowedAsync(long workspace, long actor, CancellationToken token)
    {
        if (await database.IsTenantDeletionOpenAsync(workspace, token) || await database.IsIdentityDeletionOpenAsync(actor, token)) return false;
        var seat = await database.ActiveMerchantMemberships(actor).AsNoTracking().FirstOrDefaultAsync(row => row.AccountId == workspace, token);
        return seat is not null && MerchantPermissions.Allows(seat.Role, MerchantPermission.Consume, seat.Purchase, seat.Consume) &&
            await database.Users.AnyAsync(user => user.Id == actor && user.Kind == UserKind.Merchant && user.IsActive && user.EmailConfirmed, token);
    }

    private async Task<IReadOnlyList<AiProviderView>> LocalRoutesAsync(BillingService service, CancellationToken token)
    {
        var providers = await Providers.AsNoTracking().OrderBy(row => row.Id).Take(100).ToListAsync(token);
        return providers.Select(row => new AiProviderView(row.Id, Document(row).Public))
            .Where(row => LocalAllowed(row.Settings, service))
            .OrderBy(row => row.Settings.Priority).ThenBy(row => row.Id).ToArray();
    }

    private bool LocalAllowed(AiProviderSettings settings, BillingService service) =>
        !settings.Policy.Archived && settings.Active && settings.Services.Contains(service) && AiContracts.Supports(settings.Kind, service) &&
        (settings.Environment == "All" || settings.Environment == environment.EnvironmentName) &&
        settings.Kind switch
        {
            AiProviderKind.LocalImage => AiContracts.ImageRoute(settings),
            AiProviderKind.Ollama => AiContracts.LocalModel(settings.Model),
            _ => false
        };

    private async Task<List<WorkerView>> WorkersCoreAsync(CancellationToken token) =>
        (await Workers.AsNoTracking().OrderBy(row => row.Name).Take(100).ToListAsync(token)).Select(View).ToList();

    private static WorkerView View(AiWorkerRecord row) => new(row.Id, new(row.Name, row.Active, row.Images, row.Text, row.Version),
        row.SeenUtc, Read<string[]>(row.Models), row.ImageReady);

    private static bool SupportsWorker(WorkerView worker, AiProviderSettings provider, bool online, DateTime now) =>
        worker.Settings.Active && (!online || worker.SeenUtc >= now.AddMinutes(-2)) &&
        (provider.Kind == AiProviderKind.LocalImage ? worker.Settings.Images && (!online || worker.ImageReady) &&
            (worker.Models.Contains(AiContracts.SegmentationModel) == (provider.Model == AiContracts.SegmentationModel)) :
            provider.Kind == AiProviderKind.Ollama && worker.Settings.Text && (!online || worker.Models.Contains(provider.Model, StringComparer.Ordinal)));

    private async Task<(Dictionary<BillingService, AiProviderView> Routes, string? Error)> ResolveAsync(IEnumerable<BillingService> services,
        IReadOnlyList<WorkerView> workers, CancellationToken token)
    {
        var state = await RouteStateAsync(workers, token);
        var result = new Dictionary<BillingService, AiProviderView>();
        var metered = new HashSet<long>();
        foreach (var service in services.Distinct())
        {
            var decision = Decide(state, service);
            if (decision.Route is null || decision.Problem != null)
                return (result, decision.Problem == "Ai.Paused" ? "Ai.RouteOff" : "Ai.ProviderUnavailable");
            if (decision.Route.Alternatives.Length == 0 && decision.Route.Credential.HasValue && metered.Add(decision.Route.Id) &&
                await QuotaAsync(decision.Route.Id, state.Documents[decision.Route.Id], decision.Route.Settings.DailyLimit, token))
                return (result, "Ai.ProviderUnavailable");
            result.Add(service, decision.Route);
        }
        return (result, null);
    }

    public async Task<ProcessingReadiness?> ReadinessAsync(long workspace, long project, Guid quote, CancellationToken token)
    {
        if (await MerchantAsync(workspace, MerchantPermission.Consume, token) is null) return null;
        var result = await billing.ReadQuoteAsync(workspace, project, quote, token);
        if (result.Quote is not { AcceptedUtc: not null } accepted) return new(false, false, "Ai.QuoteRequired", result.Quote);
        var record = await catalog.ProjectAsync(workspace, project, token);
        if (record?.Status != ProjectStatus.ReadyForProcessing || record.Version != accepted.ProjectVersion)
            return new(false, false, "Ai.ProjectChanged", accepted);
        var workers = await WorkersCoreAsync(token);
        var (routes, error) = await ResolveAsync(accepted.Selection.Services, workers, token);
        if (error != null) return new(false, false, error, accepted);
        var recipients = routes.Values.SelectMany(r => r.Alternatives.Prepend(r)).Where(r => r.Credential.HasValue)
            .Select(r => $"{r.Settings.Kind} ({new Uri(gateway.Origin(r.Settings)!).Host})").Distinct().Order().ToArray();
        var external = recipients.Length > 0;
        var revision = ConsentRevision(routes);
        var online = routes.Values.All(route => route.Credential.HasValue ? health.Online : workers.Any(worker => SupportsWorker(worker, route.Settings, true, Now)));
        return accepted.Shortage > 0 ? new(false, online, "Billing.Insufficient", accepted) : new(true, online, null, accepted, external, string.Join(", ", recipients), revision);
    }

    private static string ConsentRevision(Dictionary<BillingService, AiProviderView> routes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            Json(routes.OrderBy(r => r.Key).Select(r => new { r.Key, Path = r.Value.Alternatives.Prepend(r.Value).Select(Pin) })))));

    public Task<AiResult> StartAsync(long workspace, long project, Guid quote, CancellationToken token) =>
        StartPublicAsync(workspace, project, quote, false, token);

    public Task<AiResult> StartPublicAsync(long workspace, long project, Guid quote, bool confirmed, CancellationToken token, string? consentRevision = null) => WriteAsync<AiResult>(async () =>
    {
        await database.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM Accounts WHERE Id = {workspace} FOR UPDATE", token);
        if (await MerchantAsync(workspace, MerchantPermission.Consume, token) is not { } actor) return new("Ai.Forbidden");
        var existing = await ProjectJobs(workspace, project).SingleOrDefaultAsync(row => row.Quote == quote, token);
        if (existing is not null) return new(Job: existing.Id);
        var readiness = await ReadinessAsync(workspace, project, quote, token);
        if (readiness?.Quote is not { } accepted || !readiness.Allowed) return new(readiness?.Error ?? "Ai.QuoteRequired");
        if (readiness.External && (!confirmed || readiness.ConsentRevision != consentRevision)) return new("Ai.PublicRequired", Field: "confirmed");
        var projectRow = (await catalog.ProjectAsync(workspace, project, token))!;
        var includeImages = accepted.Lines.Any(line => AiContracts.IsImage(line.Service) || line.Unit == PriceUnit.Image);
        var products = await catalog.ReadAsync(projectRow, accepted.Selection.Products.ToArray(), Limit, includeImages, token);
        if (products is null) return new("Ai.OperationLimit");
        var (routes, error) = await ResolveAsync(accepted.Selection.Services, await WorkersCoreAsync(token), token);
        if (error != null) return new(error);
        if (ConsentRevision(routes) != readiness.ConsentRevision) return new("Ai.ProjectChanged");
        var templates = await Prompts.AsNoTracking().Where(row => row.Active && accepted.Selection.Services.Contains(row.Service))
            .ToDictionaryAsync(row => row.Service, token);
        var job = new AiJob { Id = Guid.NewGuid(), AccountId = workspace, ProjectId = project, Quote = quote, ActorId = actor,
            CreatedUtc = Now, State = AiJobState.Pending };
        var work = new List<AiOperation>();
        foreach (var service in accepted.Selection.Services)
        {
            var route = routes[service];
            var image = AiContracts.IsImage(service);
            templates.TryGetValue(service, out var version);
            PromptView? prompt = version is null ? null : new(version.Id, version.Service, version.Version, version.Template, version.Active, version.CreatedUtc);
            var languages = new List<string>(2);
            if (accepted.Selection.Arabic) languages.Add("ar");
            if (accepted.Selection.English) languages.Add("en");
            foreach (var product in products)
            {
                if (image)
                {
                    foreach (var asset in product.Images)
                    {
                        var options = new AiImageOptions(Dimensions: product.Dimensions);
                        if (route.Settings.Model == AiContracts.SegmentationModel)
                        {
                            options = config.GetSection("AI:LocalImages").Get<AiImageOptions>() ?? new();
                            if (!AiContracts.ImageOptions(options)) return new("Ai.InvalidImage");
                        }
                        work.Add(CreateWork(job, route, service, null, product.Id, asset, null, options));
                        if (work.Count > Limit) return new("Ai.OperationLimit");
                    }
                    continue;
                }

                foreach (var language in languages)
                {
                    var facts = product.Facts with { Language = language };
                    if (route.Credential.HasValue || route.Alternatives.Any(r => r.Credential.HasValue))
                    {
                        facts = GeminiAdapter.PublicFields(facts);
                        if (!confirmed || prompt is null || !GeminiAdapter.PublicInput(facts, prompt.Template))
                            return new("Ai.PrivateInput");
                    }
                    work.Add(CreateWork(job, route, service, prompt, product.Id, null, facts, null));
                    if (work.Count > Limit) return new("Ai.OperationLimit");
                }
            }
        }
        if (work.Count == 0 || accepted.Selection.Services.Any(service => !work.Any(item => item.Service == service)))
            return new("Ai.ProjectChanged");

        var reserved = await credits.ReserveAsync(workspace, quote, job.Id, token);
        if (!reserved.Succeeded) return new(reserved.Error);
        var reservation = (await credits.ReadAsync(workspace, job.Id, token))!;
        if (BuildCharges(accepted, products, work, reservation.TrialTargets) is not { } charges) return new("Ai.QuoteMismatch");
        var started = await credits.StartAsync(workspace, job.Id, token);
        if (!started.Succeeded) return new(started.Error);
        job.ChargePlan = Json(charges);
        Jobs.Add(job);
        Operations.AddRange(work);
        foreach (var item in work)
        {
            if (routes[item.Service].OfflinePrimary is not long from) continue;
            Audit(actor, "AiProvider", from, "AiFallbackFrom", item.Id.ToString("N"));
            Audit(actor, "AiProvider", item.ProviderId, "AiFallbackTo", item.Id.ToString("N"));
        }
        projectRow.QueueProcessing(Now);
        Audit(actor, "Project", project, "ProjectProcessingQueued");
        return new(Job: job.Id);
    }, token);

    private AiOperation CreateWork(AiJob job, AiProviderView route, BillingService service, PromptView? prompt,
        long? product, long? image, ProductFacts? facts, AiImageOptions? options) => new()
    {
        Id = Guid.NewGuid(), JobId = job.Id, AccountId = job.AccountId, ProjectId = job.ProjectId, ProductId = product, ImageId = image,
        ProviderId = route.Id, Kind = route.Settings.Kind, Model = route.Settings.Model, Service = service, PromptId = prompt?.Id,
        Snapshot = Json(new AiSnapshot(route.Settings, facts is null ? null : prompt?.Template ?? AiContracts.TemplateFor(service),
            options, route.Credential, route.ModelVersion, route.Alternatives)),
        Facts = facts is null ? null : Json(AiContracts.Normalize(facts)), Language = facts?.Language,
        State = AiOperationState.Pending, AvailableUtc = Now
    };

    private static AiCharge[]? BuildCharges(QuoteView quote, IReadOnlyList<ProcessingProduct> products, List<AiOperation> work,
        IReadOnlyList<TrialTarget> targets)
    {
        var result = new List<AiCharge>();
        var byProduct = products.ToDictionary(row => row.Id);
        var trialProducts = targets.Where(item => item.Image is null).Select(item => item.Product).ToHashSet();
        var trialImages = targets.Where(item => item.Image.HasValue).ToLookup(item => item.Product, item => item.Image!.Value);
        var languages = Math.Max(1, (quote.Selection.Arabic ? 1 : 0) + (quote.Selection.English ? 1 : 0));
        foreach (var line in quote.Lines)
        {
            var imageService = AiContracts.IsImage(line.Service);
            var units = work.Where(item => item.Service == line.Service).GroupBy(item => line.Unit switch
            {
                PriceUnit.Operation => "",
                PriceUnit.Product => $"p:{item.ProductId}",
                PriceUnit.Image or PriceUnit.Language when imageService => $"i:{item.ImageId}",
                PriceUnit.Image => $"p:{item.ProductId}",
                _ => item.Id.ToString("N")
            });
            long quantity = 0, deduction = 0;
            foreach (var unit in units)
            {
                var first = unit.First();
                var product = first.ProductId!.Value;
                var weight = line.Unit == PriceUnit.Language && imageService ? languages :
                    line.Unit == PriceUnit.Image && !imageService ? byProduct[product].Images.Length : 1;
                var trial = new HashSet<TrialTarget>();
                var free = 0;
                if (line.TrialDeduction > 0)
                {
                    if (line.Unit == PriceUnit.Operation)
                    {
                        trial.UnionWith(targets.Where(item => item.Image is null || imageService));
                        free = 1;
                    }
                    else if (trialProducts.Contains(product))
                    {
                        var productImages = trialImages[product].ToHashSet();
                        if (imageService)
                        {
                            var required = unit.Select(item => item.ImageId!.Value).Distinct().ToArray();
                            if (required.All(productImages.Contains))
                            {
                                free = weight;
                                trial.UnionWith(required.Select(id => new TrialTarget(product, id)));
                            }
                        }
                        else if (line.Unit == PriceUnit.Image)
                        {
                            free = productImages.Count;
                            trial.UnionWith(productImages.Select(id => new TrialTarget(product, id)));
                        }
                        else free = weight;
                        if (free > 0) trial.Add(new(product, null));
                    }
                }
                quantity += weight;
                deduction += free * line.UnitCredits;
                result.Add(new((weight - free) * line.UnitCredits, unit.Select(item => item.Id).ToArray(), trial.ToArray()));
            }
            if (quantity != line.Quantity || deduction != line.TrialDeduction) return null;
        }
        return result.Sum(row => row.Credits) == quote.Required ? result.ToArray() : null;
    }

    public async Task<ProcessingJobView?> ReadAsync(long workspace, long project, Guid? job, int page, CancellationToken token)
    {
        if (await MerchantAsync(workspace, MerchantPermission.View, token) is null) return null;
        var jobs = ProjectJobs(workspace, project).AsNoTracking();
        var row = job.HasValue ? await jobs.SingleOrDefaultAsync(value => value.Id == job, token) :
            await jobs.OrderByDescending(value => value.CreatedUtc).FirstOrDefaultAsync(token);
        return row is null ? null : await JobViewAsync(row, page, await MerchantAsync(workspace, MerchantPermission.Consume, token) is not null, token);
    }

    private async Task<ProcessingJobView> JobViewAsync(AiJob job, int page, bool manage, CancellationToken token, bool includeOperations = true)
    {
        var query = Work(job.Id).AsNoTracking();
        var states = await query.GroupBy(row => row.State).Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count, token);
        var total = states.Values.Sum();
        var pages = Math.Max(1, (total + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 1, pages);
        var rows = includeOperations
            ? await query.OrderBy(row => row.ProductId).ThenBy(row => row.Service).ThenBy(row => row.Id)
                .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(token)
            : [];
        var metrics = new Dictionary<Guid, AiAttempt>();
        if (job.AccountId is null && rows.Count > 0)
        {
            var references = rows.Where(row => row.LeaseId.HasValue).Select(row => row.LeaseId!.Value).ToArray();
            metrics = await Attempts.AsNoTracking().Where(row => references.Contains(row.Id)).ToDictionaryAsync(row => row.Id, token);
        }
        var items = rows.Select(row => new ProcessingOperationView(row.Id, row.ProductId, row.Service, row.Language, row.State, row.Error,
            row.ResultKey is not null, row.ResultJson is null ? null : Read<AiTextOutput>(row.ResultJson), row.Attempts, row.ImageWarning,
            job.AccountId is null ? Metric(row, metrics.GetValueOrDefault(row.LeaseId ?? Guid.Empty)) : null)).ToArray();
        var pending = states.GetValueOrDefault(AiOperationState.Pending);
        var running = states.GetValueOrDefault(AiOperationState.Running);
        var online = pending == 0 || await OnlineAsync(query, token);
        return new(job.Id, job.AccountId, job.ProjectId, job.Quote, job.State, job.CreatedUtc, pending, running, states.GetValueOrDefault(AiOperationState.Succeeded),
            states.GetValueOrDefault(AiOperationState.Failed), states.GetValueOrDefault(AiOperationState.Cancelled), job.Credits, online, manage, items, page, pages);
    }

    private static PlaygroundOperation Metric(AiOperation row, AiAttempt? attempt)
    {
        var input = row.Facts is null ? null : Read<ProductFacts>(row.Facts);
        var provider = Read<AiSnapshot>(row.Snapshot).Provider;
        return new(provider.Name, row.Model, input is null ? null : input.ProductName + "\n" + input.OriginalDescription,
            attempt?.DurationMs, attempt?.InputTokens, attempt?.OutputTokens, attempt?.EstimatedCost ?? (attempt?.CostKind == AiCostKind.Estimated ? attempt.ProviderCost : null),
            attempt?.Currency, attempt?.CostKind == AiCostKind.Measured ? attempt.ProviderCost : null,
            Read<AiSnapshot>(row.Snapshot).SafeResponse);
    }

    private async Task<bool> OnlineAsync(IQueryable<AiOperation> query, CancellationToken token)
    {
        var pending = await query.Where(row => row.State == AiOperationState.Pending).Select(row => new { row.ProviderId, row.Kind, row.Model })
            .Distinct().Take(100).ToListAsync(token);
        var workers = await WorkersCoreAsync(token);
        return pending.All(item => AiContracts.External(item.Kind) ? health.Online : workers.Any(worker => worker.Settings.Active && worker.SeenUtc >= Now.AddMinutes(-2) &&
            (item.Kind == AiProviderKind.LocalImage ? worker.Settings.Images && worker.ImageReady &&
                (worker.Models.Contains(AiContracts.SegmentationModel) == (item.Model == AiContracts.SegmentationModel)) :
                item.Kind == AiProviderKind.Ollama && worker.Settings.Text && worker.Models.Contains(item.Model))));
    }

    public async Task<AiFile?> ResultAsync(long workspace, long project, Guid operation, CancellationToken token)
    {
        if (await MerchantAsync(workspace, MerchantPermission.View, token) is null) return null;
        var row = await Operations.AsNoTracking().SingleOrDefaultAsync(item => item.Id == operation && item.AccountId == workspace &&
            item.ProjectId == project && item.State == AiOperationState.Succeeded, token);
        return await ResultFileAsync(row, token);
    }

    private async Task<AiFile?> ResultFileAsync(AiOperation? row, CancellationToken token)
    {
        if (row?.ResultKey is not { } key || row.ResultType is not { } type) return null;
        var job = await Jobs.AsNoTracking().SingleAsync(item => item.Id == row.JobId, token);
        return !Expired(job) && await storage.OpenAsync(key, token) is { } stream ? new(stream, type) : null;
    }

    public Task<AiResult> CancelAsync(long workspace, long project, Guid job, CancellationToken token) => ChangeJobAsync(workspace, project, job, true, token);
    public Task<AiResult> RetryAsync(long workspace, long project, Guid job, CancellationToken token) => ChangeJobAsync(workspace, project, job, false, token);

    private Task<AiResult> ChangeJobAsync(long workspace, long project, Guid id, bool cancel, CancellationToken token) => WriteAsync<AiResult>(async () =>
    {
        if (await MerchantAsync(workspace, MerchantPermission.Consume, token) is not { } actor) return new("Ai.Forbidden");
        var job = await ProjectJobs(workspace, project).SingleOrDefaultAsync(row => row.Id == id, token);
        if (job is null) return new("Ai.Missing");
        if (job.EndedUtc.HasValue) return new(Job: id);
        var pending = Work(id).Where(row => row.State == AiOperationState.Pending);
        if (cancel)
        {
            job.State = AiJobState.Cancelling;
            await pending.ExecuteUpdateAsync(set => set.SetProperty(row => row.State, AiOperationState.Cancelled), token);
        }
        else
            await pending.Where(row => row.Attempts > 0 && row.Error != AiFailure.Quota)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.AvailableUtc, Now), token);
        if (cancel) await FinishAsync(job, token);
        Audit(actor, "Project", project, cancel ? "ProjectProcessingCancelled" : "ProjectProcessingRetryRequested");
        return new(Job: id);
    }, token);

    private async Task FinishAsync(AiJob job, CancellationToken token)
    {
        var work = await Work(job.Id).Select(row => new { row.Id, row.State, row.LeaseId }).ToListAsync(token);
        if (job.EndedUtc.HasValue || work.Any(row => row.State is AiOperationState.Pending or AiOperationState.Running)) return;
        var done = work.Where(row => row.State == AiOperationState.Succeeded).ToDictionary(row => row.Id);
        var cancelled = job.State == AiJobState.Cancelling || work.All(row => row.State == AiOperationState.Cancelled);
        if (job.AccountId is { } workspace && job.ProjectId is { } project)
        {
            var charges = Read<AiCharge[]>(job.ChargePlan).Where(row => row.Operations.All(done.ContainsKey)).ToArray();
            var total = charges.Sum(row => row.Credits);
            var settlement = await credits.SettleAsync(workspace, job.Id, total, charges.SelectMany(row => row.Trial).Distinct().ToArray(), token);
            if (!settlement.Succeeded) throw new InvalidOperationException("Processing credit settlement was rejected.");
            job.Credits = total;
            foreach (var charge in charges.Where(row => row.Credits > 0))
            {
                var lease = done[charge.Operations[0]].LeaseId!.Value;
                var entry = await Attempts.FindAsync([lease], token);
                entry!.MerchantCredits += charge.Credits;
            }
            var record = await catalog.ProjectAsync(workspace, project, token);
            record!.FinishProcessing(done.Count > 0, cancelled, Now);
        }
        job.State = done.Count > 0 ? AiJobState.AwaitingReview : cancelled ? AiJobState.Cancelled : AiJobState.Failed;
        job.EndedUtc = Now;
    }

    // Worker and playground IDs are GUIDs. Zero denotes an unavailable numeric target ID.
    private void Audit(long actor, string entityType, long target, string action, string? correlation = null) => database.AuditLog.Add(new()
    {
        ActorId = actor, TargetId = target, EntityType = entityType, Action = action, Reason = "AiProcessing",
        AtUtc = Now, CorrelationId = correlation ?? Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N")
    });
}
