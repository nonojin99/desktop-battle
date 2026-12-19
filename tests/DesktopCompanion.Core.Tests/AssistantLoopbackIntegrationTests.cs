using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Assistant.Secrets;
using DesktopCompanion.Core.Config;
using Xunit;

namespace DesktopCompanion.Core.Tests;

/// <summary>
/// End-to-end over real HTTP: engine → factory → OpenAI-compatible provider → a local server on 127.0.0.1
/// (stands in for Ollama). No external network.
/// </summary>
public sealed class AssistantLoopbackIntegrationTests
{
    [Fact]
    public async Task HotkeyThenAction_RoundTripsThroughLocalServer()
    {
        int port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        string? receivedPath = null;
        JsonNode? receivedBody = null;
        Task server = Task.Run(async () =>
        {
            HttpListenerContext ctx = await listener.GetContextAsync();
            receivedPath = ctx.Request.Url!.AbsolutePath;
            using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
            {
                receivedBody = JsonNode.Parse(await reader.ReadToEndAsync());
            }

            byte[] reply = Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"모두 좋은 아침이에요\"}}]}");
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = reply.Length;
            await ctx.Response.OutputStream.WriteAsync(reply);
            ctx.Response.Close();
        });

        var settings = new AiSettings
        {
            Provider = LlmProviderIds.Ollama,
            Model = "local-test",
            Endpoint = $"http://127.0.0.1:{port}/v1",
            RequestTimeoutSeconds = 10
        };
        using var http = new HttpClient();
        var factory = new LlmProviderFactory(http, new InMemorySecretStore());
        var engine = new ClipboardAssistantEngine(() => settings, factory.Resolve);

        Assert.True(engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey));
        await engine.PressAsync("translate");
        await server;

        Assert.Equal(AssistantBubblePhase.Answer, engine.View.Phase);
        Assert.Equal("모두 좋은 아침이에요", engine.View.Body);
        Assert.Equal("/v1/chat/completions", receivedPath);
        Assert.Equal("local-test", receivedBody!["model"]!.GetValue<string>());
        Assert.Contains("Good morning everyone", receivedBody["messages"]![1]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task ServerDown_ShowsNetworkErrorWithRetry()
    {
        int port = FreePort(); // nothing listening
        var settings = new AiSettings { Provider = LlmProviderIds.Ollama, Model = "m", Endpoint = $"http://127.0.0.1:{port}/v1", RequestTimeoutSeconds = 5 };
        using var http = new HttpClient();
        var engine = new ClipboardAssistantEngine(() => settings, new LlmProviderFactory(http, new InMemorySecretStore()).Resolve);

        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);
        await engine.PressAsync("summarize");

        Assert.Equal(AssistantBubblePhase.Error, engine.View.Phase);
        Assert.Equal(AssistantButtonIds.Retry, engine.View.Buttons[0].Id);
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}
