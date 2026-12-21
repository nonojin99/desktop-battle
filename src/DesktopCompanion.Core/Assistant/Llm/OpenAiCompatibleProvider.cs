using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace DesktopCompanion.Core.Assistant.Llm;

/// <summary>
/// OpenAI Chat Completions (<c>POST {base}/chat/completions</c>). Also serves Ollama, LM Studio and other
/// OpenAI-compatible servers; the API key is optional for those.
/// </summary>
public sealed class OpenAiCompatibleProvider : LlmHttpProviderBase
{
    private readonly string? _apiKey;
    private readonly bool _useCompletionTokensField;

    /// <param name="useCompletionTokensField">
    /// true for api.openai.com, whose newer models reject <c>max_tokens</c>/<c>temperature</c>;
    /// false for local OpenAI-compatible servers that only know <c>max_tokens</c>.
    /// </param>
    public OpenAiCompatibleProvider(
        HttpClient http,
        string providerId,
        string model,
        Uri baseEndpoint,
        string? apiKey,
        TimeSpan timeout,
        bool useCompletionTokensField)
        : base(http, providerId, model, LlmEndpoints.Combine(baseEndpoint, "chat/completions"), timeout)
    {
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey;
        _useCompletionTokensField = useCompletionTokensField;
    }

    protected override JsonObject BuildBody(LlmRequest request)
    {
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = request.SystemPrompt }
        };

        foreach (LlmMessage m in request.Messages)
        {
            messages.Add(new JsonObject
            {
                ["role"] = m.Role == LlmRole.Assistant ? "assistant" : "user",
                ["content"] = m.Content
            });
        }

        var body = new JsonObject
        {
            ["model"] = Model,
            ["messages"] = messages
        };

        if (_useCompletionTokensField)
        {
            body["max_completion_tokens"] = request.MaxOutputTokens;
        }
        else
        {
            body["max_tokens"] = request.MaxOutputTokens;
            body["temperature"] = request.Temperature;
        }

        return body;
    }

    protected override void AddHeaders(HttpRequestMessage message)
    {
        if (_apiKey is not null)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        }
    }

    protected override string? ParseText(JsonNode root)
    {
        if (root["choices"] is not JsonArray { Count: > 0 } choices)
        {
            return null;
        }

        JsonNode? content = choices[0]?["message"]?["content"];
        if (content is JsonValue value && value.TryGetValue(out string? text))
        {
            return text;
        }

        // Some servers return content as an array of parts.
        if (content is JsonArray parts)
        {
            return string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? string.Empty));
        }

        return null;
    }
}
