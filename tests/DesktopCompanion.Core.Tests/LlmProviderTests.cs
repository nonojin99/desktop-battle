using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Assistant.Secrets;
using DesktopCompanion.Core.Config;
using Xunit;

namespace DesktopCompanion.Core.Tests;

/// <summary>Records requests and replies with a canned response; never touches the network.</summary>
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

    public FakeHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) => _respond = respond;

    public static FakeHttpHandler Json(HttpStatusCode status, string body) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }));

    public HttpRequestMessage? LastRequest { get; private set; }

    public string? LastBody { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastRequest = request;
        LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        return await _respond(request, cancellationToken);
    }
}

public sealed class LlmProviderTests
{
    private const string FakeKey = "test-key-not-real-0000";

    private static LlmRequest SampleRequest() =>
        new("system rules", new[] { new LlmMessage(LlmRole.User, "hello") }, 123, 0.3);

    [Fact]
    public async Task OpenAi_SendsBearerKeyAndChatBody_ParsesFirstChoice()
    {
        var handler = FakeHttpHandler.Json(HttpStatusCode.OK, "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\" 안녕하세요 \"}}]}");
        var provider = new OpenAiCompatibleProvider(new HttpClient(handler), "openai", "my-model", LlmEndpoints.OpenAiDefault, FakeKey, TimeSpan.FromSeconds(5), useCompletionTokensField: true);

        LlmResult result = await provider.CompleteAsync(SampleRequest());

        Assert.True(result.Success);
        Assert.Equal("안녕하세요", result.Text);
        Assert.Equal("https://api.openai.com/v1/chat/completions", handler.LastRequest!.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal(FakeKey, handler.LastRequest.Headers.Authorization.Parameter);

        JsonNode body = JsonNode.Parse(handler.LastBody!)!;
        Assert.Equal("my-model", body["model"]!.GetValue<string>());
        Assert.Equal("system", body["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("system rules", body["messages"]![0]!["content"]!.GetValue<string>());
        Assert.Equal("user", body["messages"]![1]!["role"]!.GetValue<string>());
        Assert.Equal(123, body["max_completion_tokens"]!.GetValue<int>());
        Assert.Null(body["max_tokens"]);
    }

    [Fact]
    public async Task Ollama_NoKeyHeader_UsesMaxTokens()
    {
        var handler = FakeHttpHandler.Json(HttpStatusCode.OK, "{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}");
        var provider = new OpenAiCompatibleProvider(new HttpClient(handler), "ollama", "llama", LlmEndpoints.OllamaDefault, null, TimeSpan.FromSeconds(5), useCompletionTokensField: false);

        LlmResult result = await provider.CompleteAsync(SampleRequest());

        Assert.True(result.Success);
        Assert.Null(handler.LastRequest!.Headers.Authorization);
        Assert.Equal("http://localhost:11434/v1/chat/completions", handler.LastRequest.RequestUri!.AbsoluteUri);
        JsonNode body = JsonNode.Parse(handler.LastBody!)!;
        Assert.Equal(123, body["max_tokens"]!.GetValue<int>());
    }

    [Fact]
    public async Task Anthropic_SendsVersionAndKeyHeaders_SystemField_ConcatenatesTextBlocks()
    {
        var handler = FakeHttpHandler.Json(HttpStatusCode.OK, "{\"content\":[{\"type\":\"text\",\"text\":\"첫 줄 \"},{\"type\":\"tool_use\"},{\"type\":\"text\",\"text\":\"둘째 줄\"}]}");
        var provider = new AnthropicProvider(new HttpClient(handler), "some-model", LlmEndpoints.AnthropicDefault, FakeKey, TimeSpan.FromSeconds(5));

        LlmResult result = await provider.CompleteAsync(SampleRequest());

        Assert.True(result.Success);
        Assert.Equal("첫 줄 둘째 줄", result.Text);
        Assert.Equal("https://api.anthropic.com/v1/messages", handler.LastRequest!.RequestUri!.AbsoluteUri);
        Assert.Equal(FakeKey, handler.LastRequest.Headers.GetValues("x-api-key").Single());
        Assert.Equal(AnthropicProvider.ApiVersion, handler.LastRequest.Headers.GetValues("anthropic-version").Single());

        JsonNode body = JsonNode.Parse(handler.LastBody!)!;
        Assert.Equal("system rules", body["system"]!.GetValue<string>());
        Assert.Equal(123, body["max_tokens"]!.GetValue<int>());
        Assert.Single(body["messages"]!.AsArray());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, LlmErrorKind.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, LlmErrorKind.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, LlmErrorKind.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, LlmErrorKind.ServerError)]
    [InlineData(HttpStatusCode.BadRequest, LlmErrorKind.BadResponse)]
    public async Task HttpErrors_MapToKinds_WithServerMessage(HttpStatusCode status, LlmErrorKind expected)
    {
        var handler = FakeHttpHandler.Json(status, "{\"error\":{\"message\":\"model not found\"}}");
        var provider = new OpenAiCompatibleProvider(new HttpClient(handler), "openai", "m", LlmEndpoints.OpenAiDefault, FakeKey, TimeSpan.FromSeconds(5), true);

        LlmResult result = await provider.CompleteAsync(SampleRequest());

        Assert.False(result.Success);
        Assert.Equal(expected, result.Error);
        Assert.Equal("model not found", result.ErrorDetail);
        Assert.Equal((int)status, result.HttpStatus);
    }

    [Fact]
    public async Task ErrorDetail_NeverContainsApiKey()
    {
        var handler = FakeHttpHandler.Json(HttpStatusCode.Unauthorized, "<html>nope</html>");
        var provider = new AnthropicProvider(new HttpClient(handler), "m", LlmEndpoints.AnthropicDefault, FakeKey, TimeSpan.FromSeconds(5));

        LlmResult result = await provider.CompleteAsync(SampleRequest());

        Assert.Equal(LlmErrorKind.Unauthorized, result.Error);
        Assert.DoesNotContain(FakeKey, result.ErrorDetail ?? string.Empty);
    }

    [Fact]
    public async Task MalformedOrEmptyResponse_IsBadResponse()
    {
        var notJson = new OpenAiCompatibleProvider(new HttpClient(FakeHttpHandler.Json(HttpStatusCode.OK, "not json")), "openai", "m", LlmEndpoints.OpenAiDefault, FakeKey, TimeSpan.FromSeconds(5), true);
        var noChoices = new OpenAiCompatibleProvider(new HttpClient(FakeHttpHandler.Json(HttpStatusCode.OK, "{\"choices\":[]}")), "openai", "m", LlmEndpoints.OpenAiDefault, FakeKey, TimeSpan.FromSeconds(5), true);

        Assert.Equal(LlmErrorKind.BadResponse, (await notJson.CompleteAsync(SampleRequest())).Error);
        Assert.Equal(LlmErrorKind.BadResponse, (await noChoices.CompleteAsync(SampleRequest())).Error);
    }

    [Fact]
    public async Task SlowServer_TimesOut()
    {
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var provider = new OpenAiCompatibleProvider(new HttpClient(handler), "openai", "m", LlmEndpoints.OpenAiDefault, FakeKey, TimeSpan.FromMilliseconds(100), true);

        LlmResult result = await provider.CompleteAsync(SampleRequest());

        Assert.Equal(LlmErrorKind.Timeout, result.Error);
    }

    [Fact]
    public async Task CallerCancellation_IsCancelledNotTimeout()
    {
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var provider = new OpenAiCompatibleProvider(new HttpClient(handler), "openai", "m", LlmEndpoints.OpenAiDefault, FakeKey, TimeSpan.FromSeconds(30), true);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        LlmResult result = await provider.CompleteAsync(SampleRequest(), cts.Token);

        Assert.Equal(LlmErrorKind.Cancelled, result.Error);
    }

    [Fact]
    public async Task NetworkFailure_IsNetwork()
    {
        var handler = new FakeHttpHandler((_, _) => throw new HttpRequestException("No such host is known."));
        var provider = new OpenAiCompatibleProvider(new HttpClient(handler), "openai", "m", LlmEndpoints.OpenAiDefault, FakeKey, TimeSpan.FromSeconds(5), true);

        Assert.Equal(LlmErrorKind.Network, (await provider.CompleteAsync(SampleRequest())).Error);
    }

    [Theory]
    [InlineData("https://example.com/v1", "https://example.com/v1/chat/completions")]
    [InlineData("https://example.com/v1/", "https://example.com/v1/chat/completions")]
    [InlineData("http://127.0.0.1:1234/v1", "http://127.0.0.1:1234/v1/chat/completions")]
    public void Combine_HandlesTrailingSlash(string baseUrl, string expected)
    {
        Assert.Equal(expected, LlmEndpoints.Combine(new Uri(baseUrl), "chat/completions").AbsoluteUri);
    }
}

public sealed class LlmProviderFactoryTests
{
    private static (LlmProviderFactory Factory, InMemorySecretStore Secrets) Create()
    {
        var secrets = new InMemorySecretStore();
        return (new LlmProviderFactory(new HttpClient(FakeHttpHandler.Json(HttpStatusCode.OK, "{}")), secrets), secrets);
    }

    [Fact]
    public void ProviderNone_IsNotConfigured()
    {
        (LlmProviderFactory factory, _) = Create();
        LlmProviderResolution r = factory.Resolve(new AiSettings());
        Assert.False(r.IsReady);
        Assert.Equal(LlmErrorKind.NotConfigured, r.Error);
    }

    [Fact]
    public void MissingModel_IsNotConfigured()
    {
        (LlmProviderFactory factory, _) = Create();
        LlmProviderResolution r = factory.Resolve(new AiSettings { Provider = "ollama", Model = " " });
        Assert.Equal(LlmErrorKind.NotConfigured, r.Error);
    }

    [Theory]
    [InlineData("openai")]
    [InlineData("anthropic")]
    public void CloudProviderWithoutKey_IsMissingApiKey(string provider)
    {
        (LlmProviderFactory factory, _) = Create();
        LlmProviderResolution r = factory.Resolve(new AiSettings { Provider = provider, Model = "m" });
        Assert.Equal(LlmErrorKind.MissingApiKey, r.Error);
    }

    [Fact]
    public void AnthropicWithStoredKey_IsReady()
    {
        (LlmProviderFactory factory, InMemorySecretStore secrets) = Create();
        secrets.Set(LlmProviderIds.ApiKeySecretName("anthropic"), "k");
        LlmProviderResolution r = factory.Resolve(new AiSettings { Provider = "anthropic", Model = "m" });
        Assert.True(r.IsReady);
        Assert.IsType<AnthropicProvider>(r.Provider);
    }

    [Fact]
    public void OllamaWithoutKey_IsReady()
    {
        (LlmProviderFactory factory, _) = Create();
        LlmProviderResolution r = factory.Resolve(new AiSettings { Provider = "ollama", Model = "llama" });
        Assert.True(r.IsReady);
    }

    [Fact]
    public void OpenAiCompatibleLocalServer_DoesNotNeedKey()
    {
        (LlmProviderFactory factory, _) = Create();
        LlmProviderResolution r = factory.Resolve(new AiSettings { Provider = "openai", Model = "local", Endpoint = "http://localhost:1234/v1" });
        Assert.True(r.IsReady);
    }

    [Theory]
    [InlineData("http://example.com/v1")]
    [InlineData("ftp://example.com")]
    [InlineData("not a url")]
    public void InsecureOrInvalidEndpoint_IsRejected(string endpoint)
    {
        (LlmProviderFactory factory, InMemorySecretStore secrets) = Create();
        secrets.Set(LlmProviderIds.ApiKeySecretName("openai"), "k");
        LlmProviderResolution r = factory.Resolve(new AiSettings { Provider = "openai", Model = "m", Endpoint = endpoint });
        Assert.False(r.IsReady);
        Assert.Equal(LlmErrorKind.NotConfigured, r.Error);
    }

    [Theory]
    [InlineData("OpenAI", "openai")]
    [InlineData("gemini", "none")]
    [InlineData(null, "none")]
    public void ProviderIds_Normalize(string? raw, string expected)
    {
        Assert.Equal(expected, LlmProviderIds.Normalize(raw));
    }
}
