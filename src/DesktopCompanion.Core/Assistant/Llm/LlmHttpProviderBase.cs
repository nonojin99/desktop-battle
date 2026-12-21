using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DesktopCompanion.Core.Assistant.Llm;

/// <summary>
/// Shared HTTP plumbing for JSON chat APIs: per-request timeout, status → <see cref="LlmErrorKind"/> mapping,
/// and safe error-detail extraction (never echoes request headers, so API keys cannot leak into the UI or logs).
/// </summary>
public abstract class LlmHttpProviderBase : ILlmProvider
{
    private const int MaxErrorDetailChars = 200;

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    protected LlmHttpProviderBase(HttpClient http, string providerId, string model, Uri endpoint, TimeSpan timeout)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ProviderId = providerId;
        Model = model;
        Endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _timeout = timeout <= TimeSpan.Zero ? TimeSpan.FromSeconds(30) : timeout;
    }

    public string ProviderId { get; }

    public string Model { get; }

    /// <summary>Full request URL (base endpoint plus API path).</summary>
    public Uri Endpoint { get; }

    public async Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var timeoutCts = new CancellationTokenSource(_timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            using HttpRequestMessage message = new(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(BuildBody(request).ToJsonString(), Encoding.UTF8, "application/json")
            };
            AddHeaders(message);

            using HttpResponseMessage response = await _http
                .SendAsync(message, HttpCompletionOption.ResponseContentRead, linked.Token)
                .ConfigureAwait(false);

            string payload = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                return LlmResult.Fail(MapStatus(response.StatusCode), ExtractErrorDetail(payload), status);
            }

            JsonNode? root;
            try
            {
                root = JsonNode.Parse(payload);
            }
            catch (JsonException)
            {
                return LlmResult.Fail(LlmErrorKind.BadResponse, "응답을 JSON으로 읽지 못했어요.", status);
            }

            string? text;
            try
            {
                text = root is null ? null : ParseText(root);
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentOutOfRangeException)
            {
                text = null; // unexpected JSON shape
            }

            return string.IsNullOrWhiteSpace(text)
                ? LlmResult.Fail(LlmErrorKind.BadResponse, "응답에 글이 없어요.", status)
                : LlmResult.Ok(text.Trim());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return LlmResult.Fail(LlmErrorKind.Cancelled);
        }
        catch (OperationCanceledException)
        {
            return LlmResult.Fail(LlmErrorKind.Timeout, $"{_timeout.TotalSeconds:0}초 안에 답이 오지 않았어요.");
        }
        catch (HttpRequestException ex)
        {
            return LlmResult.Fail(LlmErrorKind.Network, Truncate(ex.Message));
        }
    }

    protected abstract JsonObject BuildBody(LlmRequest request);

    protected abstract void AddHeaders(HttpRequestMessage message);

    protected abstract string? ParseText(JsonNode root);

    internal static LlmErrorKind MapStatus(HttpStatusCode status) => (int)status switch
    {
        401 or 403 => LlmErrorKind.Unauthorized,
        408 => LlmErrorKind.Timeout,
        429 => LlmErrorKind.RateLimited,
        >= 500 => LlmErrorKind.ServerError,
        _ => LlmErrorKind.BadResponse
    };

    internal static string? ExtractErrorDetail(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            JsonNode? root = JsonNode.Parse(payload);
            JsonNode? error = root?["error"];
            string? message = error is JsonObject
                ? error["message"]?.GetValue<string>()
                : error?.GetValue<string>();
            message ??= root?["message"]?.GetValue<string>();
            return message is null ? null : Truncate(message);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static string Truncate(string value) =>
        value.Length <= MaxErrorDetailChars ? value : value[..MaxErrorDetailChars] + "…";
}
