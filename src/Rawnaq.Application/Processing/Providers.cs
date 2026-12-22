using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;

namespace Rawnaq.Application.Processing;

public sealed record ModelPrice(string Model, decimal Request, decimal InputMillion, decimal OutputMillion);

public sealed record ProviderPolicy
{
    public string? BaseUrl { get; init; }
    public string? Organization { get; init; }
    public int Rpm { get; init; } = 6;
    public int? Tpm { get; init; }
    public decimal? DailyBudget { get; init; }
    public decimal? MonthlyBudget { get; init; }
    public ModelPrice[] Prices { get; init; } = [];
    public bool Archived { get; init; }
    public BillingService[]? Allowed { get; init; }
}

public static class ProviderEndpoints
{
    public static string? Default(AiProviderKind kind) => kind switch
    {
        AiProviderKind.OpenAI => "https://api.openai.com/v1",
        AiProviderKind.Groq => "https://api.groq.com/openai/v1",
        AiProviderKind.Claude => "https://api.anthropic.com/v1",
        AiProviderKind.DeepSeek => "https://api.deepseek.com",
        AiProviderKind.OpenRouter => "https://openrouter.ai/api/v1",
        AiProviderKind.Gemini => "https://generativelanguage.googleapis.com/v1beta",
        _ => null
    };
}

public sealed record ProviderSummary(long Id, int Today, DateTime? Success, DateTime? Failure,
    decimal? MonthCost, DateTime? Connection, AiFailure? Status);
public sealed record RequestMeter(Guid Request, long Provider, string Model, BillingService Service, long? Merchant,
    long? Project, DateTime Started, DateTime? Ended, AiFailure Error, int? Input, int? Output, int Images,
    int? Duration, decimal? Estimate, decimal? Measured, string? Currency);
public sealed record ProviderReport(ProviderSummary[] Summary, RequestMeter[] Requests, bool More);
