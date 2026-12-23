using System.Net;
using System.Text.Json;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;
using Rawnaq.Infrastructure.Processing;

namespace Rawnaq.IntegrationTests;

internal sealed class GeminiHttp(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    internal static HttpResponseMessage Json(object data) => new(HttpStatusCode.OK)
        { Content = new StringContent(JsonSerializer.Serialize(data)) };

    internal static HttpResponseMessage Generation(string text, string[]? keywords = null) => Json(new
    {
        candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new
        {
            text = JsonSerializer.Serialize(new { text, keywords = keywords ?? [], missing = Array.Empty<string>() })
        } } } } },
        usageMetadata = new { promptTokenCount = 20, candidatesTokenCount = 4 }
    });

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Assert.Equal("https", request.RequestUri!.Scheme);
        Assert.Equal("generativelanguage.googleapis.com", request.RequestUri.Host);
        Assert.DoesNotContain(request.Headers.GetValues("x-goog-api-key").Single(), request.RequestUri.AbsoluteUri);
        return respond(request);
    }
}

public sealed class GeminiAdapterTests
{
    [Fact]
    public async Task Catalog_rejects_cycles_and_conflicting_versions_and_non_text_models()
    {
        var token = TestContext.Current.CancellationToken;
        var key = Guid.NewGuid().ToString("N");
        var calls = 0;
        using var cyclic = new GeminiAdapter(new GeminiHttp(_ =>
        {
            calls++;
            return Task.FromResult(GeminiHttp.Json(new { models = Array.Empty<object>(), nextPageToken = "same" }));
        }));
        Assert.Equal(AiFailure.InvalidOutput, (await cyclic.ListAsync(key, token)).Failure);
        Assert.Equal(2, calls);
        using var catalog = new GeminiAdapter(new GeminiHttp(_ => Task.FromResult(GeminiHttp.Json(new
        {
            models = new[] { ("duplicate", "1", "TEXT"), ("duplicate", "2", "TEXT"), ("vision", "1", "IMAGE") }
                .Select(m => new { name = "models/gemini-" + m.Item1, version = m.Item2,
                    supportedGenerationMethods = new[] { "generateContent" }, inputModalities = new[] { m.Item3 } })
        }))));
        var result = await catalog.ListAsync(key, token);
        Assert.Equal(AiFailure.None, result.Failure);
        Assert.Equal(2, result.Models.Length);
        Assert.All(result.Models, m => Assert.False(m.Candidate));
    }

    [Fact]
    public async Task Private_fields_and_sensitive_templates_fail_before_transport()
    {
        using var adapter = new GeminiAdapter(new GeminiHttp(_ => throw new InvalidOperationException("Transport reached")));
        var facts = GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en"));
        foreach (var (product, template) in new[] { (facts with { Brand = "private@example.invalid" }, "Title"),
            (facts, "رقم الهاتف ٠١٢٣٤٥٦٧٨٩"), (facts with { Sku = "private" }, "Title"),
            (facts, "api-key=private"), (facts with { Language = "untrusted" }, "Title") })
        {
            var result = await adapter.GenerateAsync(Guid.NewGuid().ToString("N"), "gemini-fixture", BillingService.ProductTitle,
                product, template, false, TestContext.Current.CancellationToken);
            Assert.Equal(AiFailure.Rejected, result.Failure);
        }
    }

    [Fact]
    public async Task Catalog_is_bounded_filtered_normalized_and_deduplicated()
    {
        var count = 0;
        using var adapter = new GeminiAdapter(new GeminiHttp(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            if (++count == 1) return Task.FromResult(GeminiHttp.Json(new
            {
                models = new[] { new { name = "models/gemini-fixture", supportedGenerationMethods = new[] { "generateContent" } } },
                nextPageToken = "x&y"
            }));
            Assert.Contains("pageToken=x%26y", request.RequestUri!.Query);
            return Task.FromResult(GeminiHttp.Json(new
            {
                models = new[]
                {
                    new { name = "gemini-fixture", supportedGenerationMethods = new[] { "generateContent" } },
                    new { name = "models/gemini-tts", supportedGenerationMethods = new[] { "generateContent" } },
                    new { name = "models/gemini-other", supportedGenerationMethods = new[] { "embedContent" } },
                    new { name = "models/../../bad", supportedGenerationMethods = new[] { "generateContent" } }
                }
            }));
        }));
        var result = await adapter.ListAsync(Guid.NewGuid().ToString(), TestContext.Current.CancellationToken);
        Assert.Equal(2, count);
        Assert.Equal(3, result.Models.Length);
        Assert.Equal("gemini-fixture", Assert.Single(result.Models, m => m.Candidate).Id);
    }

    [Theory]
    [InlineData(400, AiFailure.InvalidKey)]
    [InlineData(401, AiFailure.InvalidKey)]
    [InlineData(403, AiFailure.Restricted)]
    [InlineData(404, AiFailure.ModelUnavailable)]
    [InlineData(429, AiFailure.Quota)]
    [InlineData(408, AiFailure.RequestTimeout)]
    [InlineData(500, AiFailure.ProviderInternal)]
    [InlineData(503, AiFailure.ProviderBusy)]
    [InlineData(504, AiFailure.GatewayTimeout)]
    [InlineData(4, AiFailure.BadArgument)]
    [InlineData(302, AiFailure.Rejected)]
    [InlineData(200, AiFailure.MalformedResponse)]
    [InlineData(0, AiFailure.TimedOut)]
    [InlineData(1, AiFailure.Blocked)]
    [InlineData(2, AiFailure.InvalidOutput)]
    [InlineData(3, AiFailure.InvalidOutput)]
    public async Task Generation_fails_closed(int status, AiFailure expected)
    {
        var secret = Guid.NewGuid().ToString("N");
        var calls = 0;
        using var adapter = new GeminiAdapter(new GeminiHttp(_ =>
        {
            calls++;
            return Task.FromResult(status switch
            {
            4 => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("invalid") },
            400 => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(
                JsonSerializer.Serialize(new { error = new { message = secret, details = new[] { new { reason = "API_KEY_INVALID" } } } })) },
            0 => throw new TaskCanceledException(),
            1 => GeminiHttp.Json(new { promptFeedback = new { blockReason = "SAFETY" } }),
            2 => GeminiHttp.Generation(""),
            3 => GeminiHttp.Generation("Guaranteed waterproof"),
            _ => new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("API_KEY_INVALID " + secret) }
            });
        }));
        var result = await adapter.GenerateAsync(secret, "gemini-fixture", BillingService.ProductTitle,
            GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), "Select title", true, TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        Assert.Equal(expected, result.Failure);
        Assert.Null(result.Json);
        Assert.DoesNotContain(secret, result.ToString());
    }

    [Fact]
    public async Task All_nine_text_services_use_validated_facts_and_images_never_leave()
    {
        var sent = 0;
        using var adapter = new GeminiAdapter(new GeminiHttp(async request =>
        {
            var body = await request.Content!.ReadAsStringAsync();
            Assert.DoesNotContain("private-fixture", body);
            Assert.Contains("responseJsonSchema", body);
            sent++;
            return GeminiHttp.Generation("Cotton", ["Cotton"]);
        }));
        var facts = GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en") with
            { Sku = "private-fixture", BrandInstructions = "private-fixture", OriginalDescription = "Cotton" });
        foreach (var service in Enum.GetValues<BillingService>())
        {
            var result = await adapter.GenerateAsync(Guid.NewGuid().ToString(), "gemini-fixture", service, facts,
                AiContracts.TemplateFor(service), false, TestContext.Current.CancellationToken);
            Assert.Equal((int)service >= 8 ? AiFailure.None : AiFailure.Rejected, result.Failure);
        }
        Assert.False(GeminiAdapter.PublicInput(facts with { Brand = "personal@example.invalid" }, "Title"));
        Assert.Equal(9, sent);
    }
    [Theory]
    [InlineData("gemini-2.5-pro", true, 640, "thinkingBudget")]
    [InlineData("gemini-3-flash-preview", true, 2048, "thinkingLevel")]
    [InlineData("gemini-2.5-flash", false, 1024, "thinkingBudget")]
    [InlineData("gemini-fixture", false, 512, null)]
    public async Task Probe_contract_and_visible_parts(string model, bool basic, int limit, string? control)
    {
        var key = Guid.NewGuid().ToString("N");
        var calls = 0;
        using var adapter = new GeminiAdapter(new GeminiHttp(async request =>
        {
            calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/v1beta/models/" + model + ":generateContent", request.RequestUri!.AbsolutePath);
            Assert.Equal(key, request.Headers.GetValues("x-goog-api-key").Single());
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = body.RootElement;
            var config = root.GetProperty("generationConfig");
            Assert.Equal(limit, config.GetProperty("maxOutputTokens").GetInt32());
            Assert.Equal(!basic, root.TryGetProperty("systemInstruction", out _));
            Assert.Equal(!basic, config.TryGetProperty("responseJsonSchema", out _));
            Assert.Equal(!basic, config.TryGetProperty("responseMimeType", out _));
            Assert.False(config.TryGetProperty("temperature", out _));
            if (control == null) Assert.False(config.TryGetProperty("thinkingConfig", out _));
            else Assert.Equal(control, Assert.Single(config.GetProperty("thinkingConfig").EnumerateObject()).Name);
            var content = root.GetProperty("contents")[0];
            Assert.Equal("user", content.GetProperty("role").GetString());
            if (basic) Assert.Equal("Reply with exactly OK", content.GetProperty("parts")[0].GetProperty("text").GetString());
            var reply = basic ? "OK" : JsonSerializer.Serialize(new { text = AiContracts.SyntheticName,
                keywords = Array.Empty<string>(), missing = Array.Empty<string>() });
            return GeminiHttp.Json(new
            {
                candidates = new[] { new { finishReason = "STOP", finishMessage = key, content = new { parts = new object[]
                    { new { thought = true, text = key }, new { text = reply[..1] }, new { thoughtSignature = key }, new { text = reply[1..] } } } } },
                usageMetadata = new { promptTokenCount = 8, candidatesTokenCount = 1, thoughtsTokenCount = 12, totalTokenCount = 21 }
            });
        }));
        var result = await adapter.GenerateAsync(key, "models/" + model, BillingService.ProductTitle,
            GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), "Select title", true, TestContext.Current.CancellationToken, basic: basic);
        Assert.Equal(1, calls);
        Assert.Equal(AiFailure.None, result.Failure);
        Assert.Equal(12, result.Details!.Thinking);
        Assert.Equal(21, result.Details.Total);
        Assert.Equal(1, result.OutputTokens);
        Assert.DoesNotContain(key, JsonSerializer.Serialize(result));
        Assert.Equal(basic, result.Json == null);
    }

    [Theory]
    [InlineData("MAX_TOKENS", AiFailure.MaxTokens)]
    [InlineData("SAFETY", AiFailure.Safety)]
    [InlineData("RECITATION", AiFailure.Recitation)]
    [InlineData("STOP", AiFailure.EmptyResponse)]
    [InlineData("empty", AiFailure.EmptyResponse)]
    [InlineData("ratings", AiFailure.Safety)]
    [InlineData("lost", AiFailure.Network)]
    [InlineData("wrong", AiFailure.InvalidOutput)]
    public async Task Incomplete_generation_never_exposes_reasoning_or_replays(string reason, AiFailure expected)
    {
        var calls = 0;
        using var adapter = new GeminiAdapter(new GeminiHttp(_ =>
        {
            calls++;
            if (reason == "lost") throw new IOException("hidden");
            var candidate = new { finishReason = reason is "ratings" or "wrong" ? "STOP" : reason,
                safetyRatings = new[] { new { blocked = reason == "ratings" } },
                content = new { parts = new[] { new { thought = reason != "wrong", text = "hidden" } } } };
            return Task.FromResult(GeminiHttp.Json(new { candidates = new[] { candidate }.Take(reason == "empty" ? 0 : 1),
                usageMetadata = new { candidatesTokenCount = 0, thoughtsTokenCount = 512 } }));
        }));
        var result = await adapter.GenerateAsync(Guid.NewGuid().ToString("N"), "gemini-fixture", BillingService.ProductTitle,
            GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), "Select title", false, TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        Assert.Equal(expected, result.Failure);
        Assert.Null(result.Json);
        Assert.Null(result.InputTokens);
        if (reason != "lost") Assert.Equal(0, result.OutputTokens);
        Assert.DoesNotContain("hidden", JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task Catalog_capabilities_bound_probe_without_guessing_new_thinking_parameters()
    {
        var calls = 0;
        using var adapter = new GeminiAdapter(new GeminiHttp(async request =>
        {
            calls++;
            if (request.Method == HttpMethod.Get)
                return GeminiHttp.Json(new { models = new[] { new { name = "models/gemini-fixture", thinking = true,
                    outputTokenLimit = 1350, supportedGenerationMethods = new[] { "generateContent" } } } });
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var config = payload.RootElement.GetProperty("generationConfig");
            Assert.Equal(1350, config.GetProperty("maxOutputTokens").GetInt32());
            Assert.False(config.TryGetProperty("thinkingConfig", out _));
            return GeminiHttp.Json(new { candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new { text = "OK" } } } } } });
        }));
        var key = Guid.NewGuid().ToString("N");
        var token = TestContext.Current.CancellationToken;
        var model = Assert.Single((await adapter.ListAsync(key, token)).Models);
        Assert.Equal(1, calls);
        var result = await adapter.GenerateAsync(key, model.Id, BillingService.ProductTitle,
            GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), "Select title", true, token, basic: true, info: model);
        Assert.Equal(AiFailure.None, result.Failure);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Cancellation_and_double_prefix_never_send()
    {
        var calls = 0;
        using var adapter = new GeminiAdapter(new GeminiHttp(_ => { calls++; throw new IOException(); }));
        Task<AiExecution> Generate(string id, CancellationToken token) => adapter.GenerateAsync(Guid.NewGuid().ToString("N"), id,
            BillingService.ProductTitle, GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), "Select title", true, token);
        Assert.Equal(AiFailure.Cancelled, (await Generate("gemini-fixture", new CancellationToken(true))).Failure);
        Assert.Equal(AiFailure.Rejected, (await Generate("models/models/gemini-fixture", TestContext.Current.CancellationToken)).Failure);
        Assert.Equal(0, calls);
    }
}
