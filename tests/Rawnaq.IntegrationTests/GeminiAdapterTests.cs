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
    [InlineData(503, AiFailure.Uncertain)]
    [InlineData(302, AiFailure.Rejected)]
    [InlineData(200, AiFailure.InvalidOutput)]
    [InlineData(0, AiFailure.TimedOut)]
    [InlineData(1, AiFailure.Blocked)]
    [InlineData(2, AiFailure.InvalidOutput)]
    [InlineData(3, AiFailure.InvalidOutput)]
    public async Task Generation_fails_closed(int status, AiFailure expected)
    {
        var secret = Guid.NewGuid().ToString("N");
        using var adapter = new GeminiAdapter(new GeminiHttp(_ => Task.FromResult(status switch
        {
            0 => throw new TaskCanceledException(),
            1 => GeminiHttp.Json(new { promptFeedback = new { blockReason = "SAFETY" } }),
            2 => GeminiHttp.Generation(""),
            3 => GeminiHttp.Generation("Guaranteed waterproof"),
            _ => new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("API_KEY_INVALID " + secret) }
        })));
        var result = await adapter.GenerateAsync(secret, "gemini-fixture", BillingService.ProductTitle,
            GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), "Select title", true, TestContext.Current.CancellationToken);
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
}
