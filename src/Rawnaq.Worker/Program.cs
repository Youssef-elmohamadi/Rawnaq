using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Processing;
using Rawnaq.Worker;

if (args.Contains("--new-key", StringComparer.Ordinal))
{
    var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    Console.WriteLine($"Worker secret: {secret}");
    Console.WriteLine($"Registration digest: {Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret)))}");
    return 0;
}

if (!Uri.TryCreate(Environment.GetEnvironmentVariable("RAWNAQ_WORKER_URL"), UriKind.Absolute, out var server) ||
    server.Scheme != Uri.UriSchemeHttps || server.UserInfo.Length != 0 || server.Query.Length != 0 || server.Fragment.Length != 0 ||
    server.AbsolutePath != "/" || !Guid.TryParse(Environment.GetEnvironmentVariable("RAWNAQ_WORKER_ID"), out var id) ||
    Environment.GetEnvironmentVariable("RAWNAQ_WORKER_SECRET") is not { Length: >= 43 and <= 100 } secretValue)
{
    Console.Error.WriteLine("Configure an HTTPS Rawnaq site URL, worker ID and worker secret.");
    return 1;
}
var localEndpoint = Environment.GetEnvironmentVariable("RAWNAQ_OLLAMA_ENDPOINT");
var models = (Environment.GetEnvironmentVariable("RAWNAQ_OLLAMA_MODELS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
if (localEndpoint is not null && (models.Length == 0 || Environment.GetEnvironmentVariable("OLLAMA_NO_CLOUD") != "1"))
{
    Console.Error.WriteLine("Local Ollama requires an approved installed model list and OLLAMA_NO_CLOUD=1.");
    return 1;
}
using var ollama = localEndpoint is null ? null : new OllamaProvider(localEndpoint, models);
using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false,
    ConnectTimeout = TimeSpan.FromSeconds(8) }) { BaseAddress = server, Timeout = TimeSpan.FromSeconds(15) };
client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secretValue);
client.DefaultRequestHeaders.Add("X-Rawnaq-Worker", id.ToString("D"));
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, args) => { args.Cancel = true; shutdown.Cancel(); };
var images = new LocalImages();
var imageReady = Environment.GetEnvironmentVariable("RAWNAQ_WORKER_IMAGES") != "0";
if (imageReady)
{
    try
    {
        using var probe = new SkiaSharp.SKBitmap(1, 1);
        imageReady = probe.GetPixels() != IntPtr.Zero;
    }
    catch (Exception error) when (error is TypeInitializationException or DllNotFoundException)
    { imageReady = false; }
}
Console.WriteLine("Rawnaq worker started. Press Ctrl+C to stop.");
while (!shutdown.IsCancellationRequested)
{
    try
    {
        var capabilities = new WorkerHello(imageReady, ollama is null ? [] : await ollama.ModelsAsync(shutdown.Token));
        using var response = await client.PostAsJsonAsync("/internal/ai-worker/claim",
            new WorkerPoll(Guid.NewGuid(), DateTimeOffset.UtcNow, capabilities), shutdown.Token);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            Console.Error.WriteLine("Worker authorization was rejected. Check the registration or rotate the credential.");
            return 2;
        }
        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            await Task.Delay(TimeSpan.FromSeconds(8), shutdown.Token);
            continue;
        }
        response.EnsureSuccessStatusCode();
        var claim = await response.Content.ReadFromJsonAsync<WorkerClaim>(cancellationToken: shutdown.Token);
        if (claim is not null) await ExecuteAsync(claim, shutdown.Token);
    }
    catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { break; }
    catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException)
    {
        Console.Error.WriteLine("Rawnaq is temporarily unavailable. Retrying connection.");
        try { await Task.Delay(TimeSpan.FromSeconds(10), shutdown.Token); }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { break; }
    }
}
return 0;

async Task ExecuteAsync(WorkerClaim claim, CancellationToken stopping)
{
    using var execute = CancellationTokenSource.CreateLinkedTokenSource(stopping);
    execute.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(claim.TimeoutSeconds - 2, 1, 238)));
    using var keepAlive = CancellationTokenSource.CreateLinkedTokenSource(stopping);
    var heartbeat = RenewAsync(claim, execute, keepAlive.Token);
    var timer = System.Diagnostics.Stopwatch.StartNew();
    await using var output = Temporary();
    var result = new WorkerCompletion(claim.Lease, null);
    try
    {
        if (claim.Kind == AiProviderKind.LocalImage)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/internal/ai-worker/asset/{claim.Operation:D}");
            request.Headers.Add("X-Rawnaq-Lease", claim.Lease.ToString("D"));
            using var source = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, execute.Token);
            source.EnsureSuccessStatusCode();
            await using var input = Temporary();
            await using var body = await source.Content.ReadAsStreamAsync(execute.Token);
            var buffer = new byte[64 * 1024];
            int count;
            while ((count = await body.ReadAsync(buffer, execute.Token)) > 0)
            {
                if (input.Length + count > AiContracts.ImageLimit) throw new InvalidDataException("Asset exceeds worker limit.");
                await input.WriteAsync(buffer.AsMemory(0, count), execute.Token);
            }
            input.Position = 0;
            var failure = await images.ProcessAsync(input, output, claim.Service, claim.Image ?? new(), execute.Token);
            result = result with { Image = failure is null, Failure = Enum.TryParse<AiFailure>(failure, out var kind) ? kind : AiFailure.None };
        }
        else if (claim.Kind == AiProviderKind.Ollama && ollama is not null)
        {
            var value = await ollama.GenerateAsync(claim.Model, claim.Instructions ?? "", claim.Facts ?? "", execute.Token);
            result = result with { Json = value.Json, Failure = value.Failure, InputTokens = value.InputTokens, OutputTokens = value.OutputTokens };
        }
        else result = result with { Failure = AiFailure.Unavailable };
    }
    catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
    { result = result with { Failure = AiFailure.TimedOut }; }
    catch (Exception error) when (error is InvalidDataException or ArgumentException)
    { result = result with { Failure = AiFailure.InvalidImage }; }
    catch (Exception error) when (error is HttpRequestException or IOException)
    { result = result with { Failure = AiFailure.Unavailable }; }

    try
    {
        result = result with { DurationMs = (int)Math.Min(timer.ElapsedMilliseconds, 300_000) };
        using var report = new HttpRequestMessage(HttpMethod.Post, $"/internal/ai-worker/report/{claim.Operation:D}");
        if (result.Image)
        {
            output.Position = 0;
            report.Content = new StreamContent(output);
            report.Content.Headers.ContentType = new("application/octet-stream");
            report.Headers.Add("X-Rawnaq-Lease", result.Lease.ToString("D"));
            report.Headers.Add("X-Rawnaq-Duration", result.DurationMs!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        else report.Content = JsonContent.Create(result);
        using var response = await client.SendAsync(report, stopping);
        Console.WriteLine(response.IsSuccessStatusCode ? "Operation outcome recorded." : "The server did not accept this operation outcome.");
    }
    finally
    {
        keepAlive.Cancel();
        try { await heartbeat; } catch (OperationCanceledException) when (keepAlive.IsCancellationRequested) { }
    }
}

async Task RenewAsync(WorkerClaim claim, CancellationTokenSource operation, CancellationToken token)
{
    using var interval = new PeriodicTimer(TimeSpan.FromSeconds(12));
    while (await interval.WaitForNextTickAsync(token))
    {
        try
        {
            using var response = await client.PostAsJsonAsync($"/internal/ai-worker/renew/{claim.Operation:D}",
                new WorkerTicket(claim.Lease), token);
            if (response.IsSuccessStatusCode) continue;
        }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { }
        operation.Cancel();
        break;
    }
}

static FileStream Temporary() => new(Path.Combine(Path.GetTempPath(), "rawnaq-work-" + Guid.NewGuid().ToString("N")),
    FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 8192, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
