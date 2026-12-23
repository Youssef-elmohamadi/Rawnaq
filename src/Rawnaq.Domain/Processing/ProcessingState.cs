namespace Rawnaq.Domain.Processing;

public enum AiProviderKind { LocalImage = 1, Ollama, Gemini, OpenAI, Groq, Claude, DeepSeek, OpenRouter, Custom }
public enum AiOperationState { Pending = 1, Running, Succeeded, Failed, Cancelled }
public enum AiJobState { Pending = 1, Running, AwaitingReview, Failed, Cancelled, Cancelling }
public enum AiImageFormat { Webp = 1, Png, Jpeg }
public enum AiCostKind { Unknown, Estimated, Measured }
public enum AiFailure { None, Unavailable, Quota, InvalidOutput, InvalidImage, AmbiguousBackground, MissingDimensions, TimedOut, Interrupted, AccessRevoked, Rejected, InvalidKey, Restricted, ModelUnavailable, Blocked, Uncertain,
    BadArgument, ProviderInternal, ProviderBusy, GatewayTimeout, MaxTokens, Safety, Recitation, EmptyResponse,
    MalformedResponse, Cancelled, Network, RequestTimeout, UnexpectedReply, ProbePending }
