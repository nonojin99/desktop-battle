using System.Net;
using System.Net.Http;
using DesktopCompanion.Core.Assistant.Secrets;
using DesktopCompanion.Core.Config;

namespace DesktopCompanion.Core.Assistant.Llm;

public static class LlmProviderIds
{
    public const string None = "none";
    public const string OpenAi = "openai";
    public const string Anthropic = "anthropic";
    public const string Ollama = "ollama";

    public static IReadOnlyList<string> All { get; } = new[] { None, OpenAi, Anthropic, Ollama };

    public static string Normalize(string? id)
    {
        string v = (id ?? string.Empty).Trim().ToLowerInvariant();
        return All.Contains(v) ? v : None;
    }

    public static string DisplayName(string? id) => Normalize(id) switch
    {
        OpenAi => "OpenAI",
        Anthropic => "Anthropic",
        Ollama => "Ollama (내 PC)",
        _ => "사용 안 함"
    };

    /// <summary>Secret-store entry name for a provider's API key.</summary>
    public static string ApiKeySecretName(string? id) => $"llm.{Normalize(id)}.apiKey";
}

public static class LlmEndpoints
{
    public static readonly Uri OpenAiDefault = new("https://api.openai.com/v1/");
    public static readonly Uri AnthropicDefault = new("https://api.anthropic.com/v1/");
    public static readonly Uri OllamaDefault = new("http://localhost:11434/v1/");

    public static Uri DefaultFor(string providerId) => LlmProviderIds.Normalize(providerId) switch
    {
        LlmProviderIds.Anthropic => AnthropicDefault,
        LlmProviderIds.Ollama => OllamaDefault,
        _ => OpenAiDefault
    };

    /// <summary>Joins a base URL and a relative API path regardless of trailing slashes.</summary>
    public static Uri Combine(Uri baseEndpoint, string relativePath)
    {
        string root = baseEndpoint.AbsoluteUri.TrimEnd('/') + "/";
        return new Uri(new Uri(root), relativePath.TrimStart('/'));
    }

    /// <summary>
    /// API keys may only travel over HTTPS; plain HTTP is allowed for loopback servers (Ollama, LM Studio) only.
    /// </summary>
    public static bool IsAllowed(Uri endpoint) =>
        endpoint.IsAbsoluteUri &&
        (endpoint.Scheme == Uri.UriSchemeHttps ||
         (endpoint.Scheme == Uri.UriSchemeHttp && IsLoopback(endpoint)));

    private static bool IsLoopback(Uri endpoint) =>
        endpoint.IsLoopback ||
        string.Equals(endpoint.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(endpoint.Host.Trim('[', ']'), out IPAddress? ip) && IPAddress.IsLoopback(ip));
}

/// <summary>
/// Builds the configured <see cref="ILlmProvider"/> from <see cref="AiSettings"/> and the API key held in an
/// <see cref="ISecretStore"/>. Returns a user-facing reason instead of throwing when something is missing.
/// </summary>
public sealed class LlmProviderFactory
{
    private readonly HttpClient _http;
    private readonly ISecretStore _secrets;

    public LlmProviderFactory(HttpClient http, ISecretStore secrets)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
    }

    public LlmProviderResolution Resolve(AiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string providerId = LlmProviderIds.Normalize(settings.Provider);
        if (providerId == LlmProviderIds.None)
        {
            return LlmProviderResolution.Failed(LlmErrorKind.NotConfigured, "AI 공급자가 아직 설정되지 않았어요. 트레이 메뉴의 'AI 비서 설정…'에서 골라 주세요.");
        }

        string model = (settings.Model ?? string.Empty).Trim();
        if (model.Length == 0)
        {
            return LlmProviderResolution.Failed(LlmErrorKind.NotConfigured, "사용할 모델 이름이 비어 있어요. 'AI 비서 설정…'에서 입력해 주세요.");
        }

        Uri endpoint = LlmEndpoints.DefaultFor(providerId);
        if (!string.IsNullOrWhiteSpace(settings.Endpoint))
        {
            if (!Uri.TryCreate(settings.Endpoint.Trim(), UriKind.Absolute, out Uri? custom))
            {
                return LlmProviderResolution.Failed(LlmErrorKind.NotConfigured, "엔드포인트 주소 형식이 올바르지 않아요.");
            }

            endpoint = custom;
        }

        if (!LlmEndpoints.IsAllowed(endpoint))
        {
            return LlmProviderResolution.Failed(LlmErrorKind.NotConfigured, "보안을 위해 https 주소(또는 내 PC의 localhost)만 쓸 수 있어요.");
        }

        string? apiKey = null;
        if (_secrets.TryGet(LlmProviderIds.ApiKeySecretName(providerId), out string? stored) && !string.IsNullOrWhiteSpace(stored))
        {
            apiKey = stored;
        }

        bool isOfficialOpenAi = string.Equals(endpoint.Host, LlmEndpoints.OpenAiDefault.Host, StringComparison.OrdinalIgnoreCase);
        bool keyRequired = providerId == LlmProviderIds.Anthropic || (providerId == LlmProviderIds.OpenAi && isOfficialOpenAi);
        if (keyRequired && apiKey is null)
        {
            return LlmProviderResolution.Failed(LlmErrorKind.MissingApiKey, $"{LlmProviderIds.DisplayName(providerId)} API 키가 저장되어 있지 않아요. 'AI 비서 설정…'에서 넣어 주세요.");
        }

        TimeSpan timeout = TimeSpan.FromSeconds(Math.Clamp(settings.RequestTimeoutSeconds, 5, 180));

        ILlmProvider provider = providerId switch
        {
            LlmProviderIds.Anthropic => new AnthropicProvider(_http, model, endpoint, apiKey!, timeout),
            LlmProviderIds.Ollama => new OpenAiCompatibleProvider(_http, providerId, model, endpoint, apiKey, timeout, useCompletionTokensField: false),
            _ => new OpenAiCompatibleProvider(_http, providerId, model, endpoint, apiKey, timeout, useCompletionTokensField: isOfficialOpenAi)
        };

        return LlmProviderResolution.Ready(provider);
    }
}
