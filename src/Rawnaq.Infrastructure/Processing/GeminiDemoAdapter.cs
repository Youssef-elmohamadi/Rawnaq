using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Infrastructure.Processing;

internal sealed class GeminiDemoAdapter(IConfiguration configuration)
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(3) });

    internal bool Allowed(string model) => configuration.GetValue<bool>("AI:Gemini:Enabled") &&
        configuration.GetValue<bool>("AI:Gemini:UnbilledConfirmed") &&
        !string.IsNullOrWhiteSpace(configuration["AI:Gemini:UnbilledProject"]) &&
        !string.IsNullOrWhiteSpace(configuration["AI:Gemini:ApiKey"]) &&
        AiContracts.ModelIdentifier(model) && !model.Contains('/') && !model.Contains(':') &&
        string.Equals(configuration["AI:Gemini:ApprovedModel"], model, StringComparison.Ordinal);

    internal static ProductFacts Sample(string language) => new(AiContracts.SyntheticName, AiContracts.SyntheticDescription,
        "Bags", "Sample brand", "Cotton", "Catalog shoppers", "Neutral", language, "", "");

    // This adapter has no input or template argument. Only this application-owned synthetic sample can leave the host.
    internal async Task<AiExecution> GenerateSampleAsync(string model, BillingService service, string language, int timeout, CancellationToken token)
    {
        if (!Allowed(model) || !AiContracts.Supports(AiProviderKind.Gemini, service))
            return new(null, AiFailure.Unavailable, null, null, 0);
        var watch = Stopwatch.StartNew();
        AiExecution Failed(AiFailure error) => new(null, error, null, null, (int)watch.ElapsedMilliseconds);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeout, 1, 10)));
        using var request = new HttpRequestMessage(HttpMethod.Post,
            new Uri("https://generativelanguage.googleapis.com/v1beta/models/" + Uri.EscapeDataString(model) + ":generateContent"));
        request.Headers.Add("x-goog-api-key", configuration["AI:Gemini:ApiKey"]);
        var facts = Sample(language);
        request.Content = JsonContent.Create(new
        {
            systemInstruction = new { parts = new[] { new { text = AiContracts.System } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = JsonSerializer.Serialize(new
            { FactData = facts, RequestedDraft = AiContracts.ResolveTemplate(AiContracts.TemplateFor(service), facts) }) } } } },
            generationConfig = new { responseMimeType = "application/json", responseJsonSchema = JsonSerializer.Deserialize<JsonElement>(AiContracts.Schema),
                maxOutputTokens = 1536, candidateCount = 1 }
        });
        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) return Failed(AiFailure.Quota);
            if (!response.IsSuccessStatusCode) return Failed(AiFailure.Rejected);
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            var bytes = new byte[64 * 1024 + 1];
            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, deadline.Token);
            if (count == bytes.Length) return Failed(AiFailure.InvalidOutput);
            using var responseJson = JsonDocument.Parse(bytes.AsMemory(0, count));
            var root = responseJson.RootElement;
            if (!root.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() != 1 ||
                !candidates[0].TryGetProperty("finishReason", out var finish) || finish.GetString() != "STOP")
                return Failed(AiFailure.InvalidOutput);
            var parts = candidates[0].GetProperty("content").GetProperty("parts");
            var json = string.Concat(parts.EnumerateArray().Where(part => !part.TryGetProperty("thought", out var thought) || !thought.GetBoolean())
                .Select(part => part.GetProperty("text").GetString()));
            if (AiContracts.ValidateOutput(json, service, facts) is null) return Failed(AiFailure.InvalidOutput);
            root.TryGetProperty("usageMetadata", out var usage);
            return new(json, AiFailure.None, Metric(usage, "promptTokenCount"), Metric(usage, "candidatesTokenCount"), (int)watch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Failed(AiFailure.TimedOut); }
        catch (Exception error) when (error is HttpRequestException or IOException) { return Failed(AiFailure.Interrupted); }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        { return Failed(AiFailure.InvalidOutput); }
    }

    private static int? Metric(JsonElement data, string key) => data.ValueKind == JsonValueKind.Object &&
        data.TryGetProperty(key, out var value) && value.TryGetInt32(out var count) && count >= 0 ? count : null;
}
