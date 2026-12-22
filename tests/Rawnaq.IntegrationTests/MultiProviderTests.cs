using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;
using Rawnaq.Infrastructure.Processing;

namespace Rawnaq.IntegrationTests;

internal sealed class ProviderHttp(Func<HttpRequestMessage, Task<HttpResponseMessage>> action) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        action(request);
}

public sealed class MultiProviderTests
{
    private const string Origin = "https://inference.example.org/v1";
    private static IConfiguration Config => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["AI:ApprovedEndpoints:0"] = Origin }).Build();
    internal static AiProviderSettings Settings(AiProviderKind kind) => new(kind.ToString(), kind, "catalog/model-a",
        false, [BillingService.ProductTitle], 4, true, 20, 1, 2, 100, "Testing", 1, "USD", Guid.Empty)
        { Policy = new() { BaseUrl = kind == AiProviderKind.Custom ? Origin : null, MonthlyBudget = 10, DailyBudget = 5 } };
    internal static HttpResponseMessage Response(string text, bool claude = false)
    {
        var json = JsonSerializer.Serialize(new { text, keywords = Array.Empty<string>(), missing = Array.Empty<string>() });
        return claude ? GeminiHttp.Json(new { stop_reason = "end_turn", content = new[] { new { type = "text", text = json } },
            usage = new { input_tokens = 10, output_tokens = 4 } }) :
            GeminiHttp.Json(new { choices = new[] { new { finish_reason = "stop", message = new { content = json } } },
                usage = new { prompt_tokens = 10, completion_tokens = 4, cost = 0.003m } });
    }

    [Theory]
    [InlineData(AiProviderKind.OpenAI, "api.openai.com")]
    [InlineData(AiProviderKind.Claude, "api.anthropic.com")]
    [InlineData(AiProviderKind.Groq, "api.groq.com")]
    [InlineData(AiProviderKind.OpenRouter, "openrouter.ai")]
    [InlineData(AiProviderKind.DeepSeek, "api.deepseek.com")]
    [InlineData(AiProviderKind.Custom, "inference.example.org")]
    public async Task Authenticated_discovery_and_generation(AiProviderKind kind, string host)
    {
        var token = TestContext.Current.CancellationToken;
        var settings = Settings(kind);
        var doc = new ProviderDocument(settings);
        var key = Guid.NewGuid().ToString("N");
        var claude = kind == AiProviderKind.Claude;
        using var gateway = new ProviderGateway(Config, new ProviderHttp(async request =>
        {
            Assert.Equal(host, request.RequestUri!.Host);
            Assert.DoesNotContain(key, request.RequestUri.ToString());
            Assert.Equal(key, claude ? request.Headers.GetValues("x-api-key").Single() : request.Headers.Authorization!.Parameter);
            if (request.Method == HttpMethod.Get)
            {
                Assert.EndsWith("/models", request.RequestUri.AbsolutePath);
                return GeminiHttp.Json(new { data = new[] { new { id = settings.Model }, new { id = key } }, has_more = false });
            }
            Assert.EndsWith(claude ? "/messages" : "/chat/completions", request.RequestUri.AbsolutePath);
            var body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain(key, body);
            Assert.Contains(AiContracts.SyntheticName, body);
            return Response(AiContracts.SyntheticName, claude);
        }));
        var (error, models) = await gateway.ListAsync(doc, key, token);
        Assert.Equal(AiFailure.None, error);
        Assert.Equal(settings.Model, Assert.Single(models).Id);
        var result = await gateway.RunAsync(doc, key, new(settings, AiContracts.TemplateFor(BillingService.ProductTitle), null),
            BillingService.ProductTitle, GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), null, token);
        Assert.Equal(AiFailure.None, result.Failure);
        Assert.Equal(10, result.InputTokens);
        Assert.Equal(4, result.OutputTokens);
        Assert.Equal(kind == AiProviderKind.OpenRouter ? 0.003m : (decimal?)null, result.MeasuredUsd);
    }

    [Theory]
    [InlineData(401, AiFailure.InvalidKey)]
    [InlineData(403, AiFailure.Restricted)]
    [InlineData(429, AiFailure.Quota)]
    [InlineData(302, AiFailure.Rejected)]
    [InlineData(408, AiFailure.Unavailable)]
    [InlineData(503, AiFailure.Unavailable)]
    [InlineData(400, AiFailure.Rejected)]
    public async Task Http_failure_never_forwards_details_or_retries(int status, AiFailure expected)
    {
        var calls = 0;
        using var gateway = new ProviderGateway(Config, new ProviderHttp(_ =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status));
        }));
        var (failure, models) = await gateway.ListAsync(new(Settings(AiProviderKind.OpenAI)), Guid.NewGuid().ToString("N"),
            TestContext.Current.CancellationToken);
        Assert.Equal(expected, failure);
        Assert.Empty(models);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, AiFailure.Unavailable)]
    [InlineData(HttpRequestError.ResponseEnded, AiFailure.Uncertain)]
    public async Task Distinguishes_failure_before_send_from_unknown_delivery(HttpRequestError error, AiFailure expected)
    {
        var calls = 0;
        using var gateway = new ProviderGateway(Config, new ProviderHttp(_ =>
        {
            calls++;
            throw new HttpRequestException(error);
        }));
        var s = Settings(AiProviderKind.OpenAI);
        var reply = await gateway.RunAsync(new(s), Guid.NewGuid().ToString("N"),
            new(s, AiContracts.TemplateFor(BillingService.ProductTitle), null), BillingService.ProductTitle,
            GeminiAdapter.PublicFields(GeminiDemoAdapter.Sample("en")), null, TestContext.Current.CancellationToken);
        Assert.Equal(expected, reply.Failure);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Endpoint_and_model_guards_and_pricing()
    {
        using var gateway = new ProviderGateway(Config);
        var custom = Settings(AiProviderKind.Custom);
        foreach (var url in new[] { "http://inference.example.org/v1", Origin + "/other", "https://127.0.0.1/v1",
            Origin + "?key=foo", "https://[::1]", "https://u@inference.example.org/v1" })
            Assert.Null(gateway.Origin(custom with { Policy = new() { BaseUrl = url } }));
        foreach (var ip in new[] { "127.0.0.1", "169.254.169.254", "10.0.0.1", "192.168.1.1", "::ffff:127.0.0.1", "100.64.1.2" })
            Assert.False(ProviderGateway.Public(IPAddress.Parse(ip)));
        Assert.False(AiContracts.Supports(AiProviderKind.Groq, BillingService.BackgroundGeneration));
        Assert.True(AiContracts.Supports(AiProviderKind.OpenAI, BillingService.BackgroundGeneration));
        var settings = custom with { Policy = new() { Prices = [new(custom.Model, 0.1m, 2, 3)] } };
        Assert.Equal(0.10005m, ProcessingService.Estimate(settings, 10, 10));
        Assert.False(ProcessingService.ValidLimits(settings with { Policy = new() { DailyBudget = -1 } }));
    }

    [Fact]
    public async Task Image_route_requires_input_and_uses_edit_endpoint()
    {
        var t = TestContext.Current.CancellationToken;
        var s = Settings(AiProviderKind.OpenAI);
        using var gateway = new ProviderGateway(Config, new ProviderHttp(async request =>
        {
            Assert.Equal("/v1/images/edits", request.RequestUri!.AbsolutePath);
            Assert.Contains("data:image/png;base64,", await request.Content!.ReadAsStringAsync(t));
            return GeminiHttp.Json(new { data = new[] { new { b64_json = "AQID" } } });
        }));
        var key = Guid.NewGuid().ToString("N");
        var reply = await gateway.RunAsync(new(s), key, new(s, null, new()), BillingService.BackgroundGeneration, null, [4,5], t);
        Assert.Equal(new byte[] { 1,2,3 }, reply.Image);
        Assert.Equal(AiFailure.InvalidImage, (await gateway.RunAsync(new(s), key, new(s, null, new()),
            BillingService.BackgroundGeneration, null, null, t)).Failure);
    }
}
