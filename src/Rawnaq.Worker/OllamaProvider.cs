using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Worker;

public sealed class OllamaProvider : ITextGenerationProvider, IDisposable
{
    private readonly Uri endpoint;
    private readonly HttpClient client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(3) }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly HashSet<string> allowed;

    public OllamaProvider(string endpoint, IEnumerable<string> models)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var value) || value.Scheme != "http" ||
            value.Host is not ("127.0.0.1" or "[::1]") || value.AbsolutePath != "/" ||
            value.UserInfo.Length != 0 || value.Query.Length != 0 || value.Fragment.Length != 0)
            throw new ArgumentException("Ollama must use a literal loopback HTTP endpoint.");
        this.endpoint = value;
        allowed = models.Where(AiContracts.LocalModel).ToHashSet(StringComparer.Ordinal);
    }

    public AiProviderKind Kind => AiProviderKind.Ollama;

    public async Task<string[]> ModelsAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var response = await client.GetAsync(new Uri(endpoint, "/api/tags"), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) return [];
            using var json = await ReadResponseAsync(response, timeout.Token);
            if (!json.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return [];
            return models.EnumerateArray().Where(item => !item.TryGetProperty("remote_host", out _) && !item.TryGetProperty("remote_model", out _))
                .Select(item => item.TryGetProperty("name", out var name) ? name.GetString() : null)
                .OfType<string>().Where(allowed.Contains).Take(40).ToArray();
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or InvalidOperationException ||
            error is OperationCanceledException && !token.IsCancellationRequested) { return []; }
    }

    public async Task<AiExecution> GenerateAsync(string model, string instructions, string facts, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        AiExecution Error(AiFailure failure) => new(null, failure, null, null, (int)clock.ElapsedMilliseconds);
        if (!allowed.Contains(model)) return Error(AiFailure.Unavailable);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "/api/generate"));
        request.Content = JsonContent.Create(new { model, prompt = facts, system = instructions, stream = false,
            format = JsonSerializer.Deserialize<JsonElement>(AiContracts.Schema), options = new { temperature = 0, num_predict = 1400 } });
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) return Error(AiFailure.Quota);
            if (!response.IsSuccessStatusCode) return Error(AiFailure.Unavailable);
            using var json = await ReadResponseAsync(response, token);
            var data = json.RootElement;
            if (!data.TryGetProperty("done", out var done) || done.ValueKind != JsonValueKind.True ||
                !data.TryGetProperty("response", out var result) || result.GetString() is not { Length: > 0 and <= AiContracts.TextLimit } text)
                return Error(AiFailure.InvalidOutput);
            return new(text, AiFailure.None, Metric(data, "prompt_eval_count"), Metric(data, "eval_count"), (int)clock.ElapsedMilliseconds);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return Error(AiFailure.InvalidOutput); }
        catch (Exception error) when (error is HttpRequestException or IOException) { return Error(AiFailure.Unavailable); }
    }

    private static async Task<JsonDocument> ReadResponseAsync(HttpResponseMessage response, CancellationToken token)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        var bytes = new byte[64 * 1024 + 1];
        var read = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, token);
        if (read == bytes.Length) throw new JsonException("Ollama response exceeded the limit.");
        return JsonDocument.Parse(bytes.AsMemory(0, read));
    }
    private static int? Metric(JsonElement data, string name) =>
        data.TryGetProperty(name, out var value) && value.TryGetInt32(out var count) && count >= 0 ? count : null;
    public void Dispose() => client.Dispose();
}
