using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace DesktopCompanion.Core.Assistant.Llm;

/// <summary>
/// Anthropic Messages API (<c>POST {base}/messages</c>, <c>x-api-key</c> + <c>anthropic-version</c> headers).
/// </summary>
public sealed class AnthropicProvider : LlmHttpProviderBase
{
    public const string ApiVersion = "2023-06-01";

    private readonly string _apiKey;

    public AnthropicProvider(HttpClient http, string model, Uri baseEndpoint, string apiKey, TimeSpan timeout)
        : base(http, LlmProviderIds.Anthropic, model, LlmEndpoints.Combine(baseEndpoint, "messages"), timeout)
    {
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? throw new ArgumentException("API key required.", nameof(apiKey)) : apiKey;
    }

    protected override JsonObject BuildBody(LlmRequest request)
    {
        var messages = new JsonArray();
        foreach (LlmMessage m in request.Messages)
        {
            messages.Add(new JsonObject
            {
                ["role"] = m.Role == LlmRole.Assistant ? "assistant" : "user",
                ["content"] = m.Content
            });
        }

        return new JsonObject
        {
            ["model"] = Model,
            ["max_tokens"] = request.MaxOutputTokens,
            ["temperature"] = request.Temperature,
            ["system"] = request.SystemPrompt,
            ["messages"] = messages
        };
    }

    protected override void AddHeaders(HttpRequestMessage message)
    {
        message.Headers.Add("x-api-key", _apiKey);
        message.Headers.Add("anthropic-version", ApiVersion);
    }

    protected override string? ParseText(JsonNode root)
    {
        if (root["content"] is not JsonArray blocks)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (JsonNode? block in blocks)
        {
            if (block?["type"]?.GetValue<string>() == "text")
            {
                sb.Append(block["text"]?.GetValue<string>());
            }
        }

        return sb.ToString();
    }
}
