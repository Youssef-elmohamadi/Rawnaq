using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using System.Text.Json;
using Rawnaq.Application.Processing;

namespace Rawnaq.Web.Processing;

internal static class WorkerEndpoints
{
    internal const string RatePolicy = "AiWorkerRequests";
    internal static void MapWorkerEndpoints(this WebApplication app)
    {
        var endpoints = app.MapGroup("/internal/ai-worker")
            .WithMetadata(new EnableRateLimitingAttribute(RatePolicy))
            .AddEndpointFilter(async (context, next) =>
            {
                var request = context.HttpContext.Request;
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                if (!request.IsHttps) return Results.Unauthorized();
                var limit = request.ContentType == "application/octet-stream" ? AiContracts.ImageLimit : 24 * 1024;
                if (request.ContentLength > limit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                var feature = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
                if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = limit;
                try { return await next(context); }
                catch (Exception error) when (error is JsonException or BadHttpRequestException)
                { return Results.BadRequest(); }
            });

        endpoints.MapPost("/heartbeat", async (HttpRequest request, IProcessingQueue queue, CancellationToken token) =>
        {
            var worker = Credentials(request);
            if (worker is null) return Results.Unauthorized();
            var heartbeat = await request.ReadFromJsonAsync<WorkerHello>(token);
            return heartbeat is not null && await queue.HeartbeatAsync(worker, heartbeat, token) ? Results.NoContent() : Results.Unauthorized();
        });
        // A separate route makes scoped workers fail closed against older hosts that ignore unknown JSON fields.
        endpoints.MapPost("/claim", Claim);
        endpoints.MapPost("/claim-selected", Claim);
        static async Task<IResult> Claim(HttpRequest request, IProcessingQueue queue, CancellationToken token)
        {
            var worker = Credentials(request);
            if (worker is null) return Results.Unauthorized();
            var message = await request.ReadFromJsonAsync<WorkerPoll>(token);
            if (message?.Capabilities is null || request.Path.Value!.TrimEnd('/').EndsWith("/claim-selected", StringComparison.OrdinalIgnoreCase)
                != (message.Capabilities.ImageModel == AiContracts.SegmentationModel)) return Results.BadRequest();
            var (authorized, claim) = await queue.ClaimAsync(worker, message, token);
            return !authorized ? Results.Unauthorized() : claim is null ? Results.NoContent() : Results.Json(claim);
        }
        endpoints.MapPost("/renew/{operation:guid}", async (Guid operation, HttpRequest request, IProcessingQueue queue, CancellationToken token) =>
        {
            var worker = Credentials(request);
            if (worker is null) return Results.Unauthorized();
            var ticket = await request.ReadFromJsonAsync<WorkerTicket>(token);
            return ticket is not null && await queue.RenewAsync(worker, operation, ticket.Lease, token) ? Results.NoContent() : Results.Unauthorized();
        });
        endpoints.MapPost("/asset/{operation:guid}", async (Guid operation, HttpRequest request, IProcessingQueue queue, CancellationToken token) =>
        {
            var worker = Credentials(request);
            if (worker is null || !Guid.TryParse(request.Headers["X-Rawnaq-Lease"], out var lease)) return Results.Unauthorized();
            var asset = await queue.AssetAsync(worker, operation, lease, token);
            return asset is null ? Results.NotFound() : Results.File(asset.Stream, asset.MediaType);
        });
        endpoints.MapPost("/report/{operation:guid}", async (Guid operation, HttpRequest request, IProcessingQueue queue, CancellationToken token) =>
        {
            var worker = Credentials(request);
            if (worker is null) return Results.Unauthorized();
            WorkerCompletion? result;
            Stream? image = null;
            if (request.ContentType == "application/octet-stream")
            {
                if (!Guid.TryParse(request.Headers["X-Rawnaq-Lease"], out var lease)) return Results.Unauthorized();
                int? milliseconds = int.TryParse(request.Headers["X-Rawnaq-Duration"], out var duration) ? duration : null;
                result = new(lease, null, DurationMs: milliseconds, Image: true);
                image = request.Body;
            }
            else result = await request.ReadFromJsonAsync<WorkerCompletion>(token);
            if (result is null) return Results.BadRequest();
            var saved = await queue.ReportAsync(worker, operation, result, image, token);
            return saved.Success ? Results.NoContent() : saved.Error == "Ai.LeaseDenied" ? Results.Unauthorized() : Results.BadRequest();
        });
    }

    private static WorkerCredentials? Credentials(HttpRequest request)
    {
        var authorization = request.Headers.Authorization.ToString();
        return Guid.TryParse(request.Headers["X-Rawnaq-Worker"], out var worker) &&
            authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && authorization.Length is >= 50 and <= 107
            ? new(worker, authorization[7..]) : null;
    }
}
