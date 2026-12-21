namespace DesktopCompanion.Core.Assistant.Llm;

public enum LlmRole
{
    User = 0,
    Assistant = 1
}

public sealed record LlmMessage(LlmRole Role, string Content);

/// <summary>
/// Provider-neutral chat request: one system prompt plus alternating user/assistant turns.
/// </summary>
public sealed record LlmRequest(
    string SystemPrompt,
    IReadOnlyList<LlmMessage> Messages,
    int MaxOutputTokens = 700,
    double Temperature = 0.3);

public enum LlmErrorKind
{
    None = 0,
    NotConfigured = 1,
    MissingApiKey = 2,
    Unauthorized = 3,
    RateLimited = 4,
    Timeout = 5,
    Network = 6,
    ServerError = 7,
    BadResponse = 8,
    Cancelled = 9
}

/// <summary>
/// Outcome of a completion. Providers never throw for HTTP / network / parse failures; they return a failed result.
/// </summary>
public sealed record LlmResult(bool Success, string Text, LlmErrorKind Error, string? ErrorDetail = null, int? HttpStatus = null)
{
    public static LlmResult Ok(string text) => new(true, text, LlmErrorKind.None);

    public static LlmResult Fail(LlmErrorKind error, string? detail = null, int? httpStatus = null) =>
        new(false, string.Empty, error, detail, httpStatus);
}

public interface ILlmProvider
{
    string ProviderId { get; }

    string Model { get; }

    Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Either a ready provider, or the reason none could be built (shown to the user in the bubble).
/// </summary>
public sealed record LlmProviderResolution(ILlmProvider? Provider, LlmErrorKind Error, string Message)
{
    public bool IsReady => Provider is not null;

    public static LlmProviderResolution Ready(ILlmProvider provider) => new(provider, LlmErrorKind.None, string.Empty);

    public static LlmProviderResolution Failed(LlmErrorKind error, string message) => new(null, error, message);
}
