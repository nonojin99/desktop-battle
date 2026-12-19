using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Config;
using Xunit;

namespace DesktopCompanion.Core.Tests;

/// <summary>Provider whose replies the test releases by hand.</summary>
internal sealed class ManualLlmProvider : ILlmProvider
{
    public List<(LlmRequest Request, TaskCompletionSource<LlmResult> Reply, CancellationToken Token)> Calls { get; } = new();

    public string ProviderId => "fake";

    public string Model => "fake-model";

    public Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        var tcs = new TaskCompletionSource<LlmResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        cancellationToken.Register(() => tcs.TrySetResult(LlmResult.Fail(LlmErrorKind.Cancelled)));
        Calls.Add((request, tcs, cancellationToken));
        return tcs.Task;
    }
}

public sealed class ClipboardAssistantEngineTests
{
    private readonly AiSettings _settings = new() { AutoAnalyzeClipboard = true, BubbleAutoHideSeconds = 15 };
    private readonly ManualLlmProvider _provider = new();
    private DateTimeOffset _now = new(2026, 12, 19, 9, 0, 0, TimeSpan.FromHours(9));
    private LlmProviderResolution? _resolutionOverride;

    private ClipboardAssistantEngine CreateEngine() =>
        new(() => _settings, _ => _resolutionOverride ?? LlmProviderResolution.Ready(_provider), () => _now);

    [Fact]
    public void AutoChange_IgnoredWhenAutoAnalyzeOff_ButHotkeyStillWorks()
    {
        _settings.AutoAnalyzeClipboard = false;
        ClipboardAssistantEngine engine = CreateEngine();

        Assert.False(engine.OnClipboardText("Good morning everyone", ClipboardTrigger.ClipboardChanged));
        Assert.False(engine.View.IsVisible);

        Assert.True(engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey));
        Assert.Equal(AssistantBubblePhase.Offer, engine.View.Phase);
        Assert.Equal("외국어 글을 복사했네요", engine.View.Title);
        Assert.Equal("translate", engine.View.Buttons[0].Id);
        Assert.True(engine.View.Buttons[0].IsPrimary);
    }

    [Fact]
    public void SensitiveContent_HotkeyShowsNotice_AutoStaysSilent_NeverCallsProvider()
    {
        ClipboardAssistantEngine engine = CreateEngine();

        Assert.False(engine.OnClipboardText("sk-proj-AbCdEfGhIjKlMnOpQrStUvWx12", ClipboardTrigger.ClipboardChanged));
        Assert.False(engine.View.IsVisible);

        Assert.True(engine.OnClipboardText("sk-proj-AbCdEfGhIjKlMnOpQrStUvWx12", ClipboardTrigger.Hotkey));
        Assert.Equal(AssistantBubblePhase.Notice, engine.View.Phase);
        Assert.Contains("API 키", engine.View.Body);
        Assert.Empty(engine.View.Buttons);
        Assert.Empty(_provider.Calls);
    }

    [Fact]
    public void SecretBeyondTruncationCap_IsStillDetected()
    {
        _settings.MaxInputChars = 500;
        ClipboardAssistantEngine engine = CreateEngine();
        string text = new string('a', 2000) + "\npassword: hunter2";

        engine.OnClipboardText(text, ClipboardTrigger.Hotkey);

        Assert.Equal(AssistantBubblePhase.Notice, engine.View.Phase);
    }

    [Fact]
    public void EmptyClipboard_HotkeyShowsNotice()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        Assert.True(engine.OnClipboardText("   ", ClipboardTrigger.Hotkey));
        Assert.Equal(AssistantBubblePhase.Notice, engine.View.Phase);
    }

    [Fact]
    public void AutoChange_DuplicateAndTooFrequent_AreIgnored()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        Assert.True(engine.OnClipboardText("Good morning everyone", ClipboardTrigger.ClipboardChanged));

        _now += TimeSpan.FromSeconds(0.5);
        Assert.False(engine.OnClipboardText("Something else entirely", ClipboardTrigger.ClipboardChanged));

        _now += TimeSpan.FromSeconds(5);
        Assert.False(engine.OnClipboardText("Good morning everyone", ClipboardTrigger.ClipboardChanged));

        Assert.True(engine.OnClipboardText("Something else entirely", ClipboardTrigger.ClipboardChanged));

        _now += TimeSpan.FromMinutes(11);
        Assert.True(engine.OnClipboardText("Good morning everyone", ClipboardTrigger.ClipboardChanged));
    }

    [Fact]
    public async Task Action_GoesThinkingThenAnswer_WithCopyAndOtherActions()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);

        Task press = engine.PressAsync("translate");
        Assert.Equal(AssistantBubblePhase.Thinking, engine.View.Phase);
        Assert.Equal(AssistantButtonIds.Cancel, Assert.Single(engine.View.Buttons).Id);
        Assert.Null(engine.AutoHideAt);

        _provider.Calls[0].Reply.SetResult(LlmResult.Ok("## 번역\n**모두** 좋은 아침이에요"));
        await press;

        Assert.Equal(AssistantBubblePhase.Answer, engine.View.Phase);
        Assert.Equal("번역\n모두 좋은 아침이에요", engine.View.Body);
        Assert.Equal(AssistantButtonIds.CopyAnswer, engine.View.Buttons[0].Id);
        Assert.DoesNotContain(engine.View.Buttons, b => b.Id == "translate");
        Assert.Contains(engine.View.Buttons, b => b.Id == "summarize");
        Assert.NotNull(engine.AutoHideAt);
    }

    [Fact]
    public async Task CopyAnswer_RaisesCommandWithAnswerText()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        AssistantCommand? command = null;
        engine.CommandRequested += c => command = c;
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);
        Task press = engine.PressAsync("translate");
        _provider.Calls[0].Reply.SetResult(LlmResult.Ok("좋은 아침"));
        await press;

        await engine.PressAsync(AssistantButtonIds.CopyAnswer);

        Assert.Equal(new AssistantCommand(AssistantButtonIds.CopyAnswer, "좋은 아침"), command);
    }

    [Fact]
    public async Task NotConfigured_ShowsErrorWithSettingsButton_WithoutCallingProvider()
    {
        _resolutionOverride = LlmProviderResolution.Failed(LlmErrorKind.MissingApiKey, "키가 없어요");
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);

        await engine.PressAsync("translate");

        Assert.Equal(AssistantBubblePhase.Error, engine.View.Phase);
        Assert.Equal("키가 없어요", engine.View.Body);
        Assert.Equal(AssistantButtonIds.OpenSettings, engine.View.Buttons[0].Id);
        Assert.Empty(_provider.Calls);
    }

    [Fact]
    public async Task TransientFailure_OffersRetry_AndRetryCallsAgain()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);
        Task first = engine.PressAsync("summarize");
        _provider.Calls[0].Reply.SetResult(LlmResult.Fail(LlmErrorKind.RateLimited, "slow down", 429));
        await first;

        Assert.Equal(AssistantBubblePhase.Error, engine.View.Phase);
        Assert.Contains("slow down", engine.View.Body);
        Assert.Equal(AssistantButtonIds.Retry, engine.View.Buttons[0].Id);

        Task retry = engine.PressAsync(AssistantButtonIds.Retry);
        Assert.Equal(2, _provider.Calls.Count);
        _provider.Calls[1].Reply.SetResult(LlmResult.Ok("요약"));
        await retry;
        Assert.Equal(AssistantBubblePhase.Answer, engine.View.Phase);
    }

    [Fact]
    public async Task SecondAction_SupersedesFirst_LateFirstReplyIsIgnored()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);

        Task first = engine.PressAsync("translate");
        Task second = engine.PressAsync("summarize");
        Assert.True(_provider.Calls[0].Token.IsCancellationRequested);

        _provider.Calls[1].Reply.SetResult(LlmResult.Ok("요약 결과"));
        await second;
        _provider.Calls[0].Reply.TrySetResult(LlmResult.Ok("늦은 번역"));
        await first;

        Assert.Equal("요약 결과", engine.View.Body);
    }

    [Fact]
    public async Task Cancel_ReturnsToOffer()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);
        Task press = engine.PressAsync("translate");

        await engine.PressAsync(AssistantButtonIds.Cancel);
        await press;

        Assert.Equal(AssistantBubblePhase.Offer, engine.View.Phase);
        Assert.True(_provider.Calls[0].Token.IsCancellationRequested);
    }

    [Fact]
    public async Task Dismiss_WhileThinking_HidesAndDropsReply()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);
        Task press = engine.PressAsync("translate");

        engine.Dismiss();
        await press;

        Assert.False(engine.View.IsVisible);
    }

    [Fact]
    public void AutoChange_WhileThinking_DoesNotInterrupt()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);
        _ = engine.PressAsync("translate");

        _now += TimeSpan.FromSeconds(10);
        Assert.False(engine.OnClipboardText("Another text here", ClipboardTrigger.ClipboardChanged));
        Assert.Equal(AssistantBubblePhase.Thinking, engine.View.Phase);
    }

    [Fact]
    public void AutoHide_WaitsForHover_ThenHides()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);

        engine.SetHovered(true);
        _now += TimeSpan.FromSeconds(20);
        engine.Tick();
        Assert.True(engine.View.IsVisible);

        engine.SetHovered(false);
        engine.Tick();
        Assert.True(engine.View.IsVisible);

        _now += TimeSpan.FromSeconds(3.1);
        engine.Tick();
        Assert.False(engine.View.IsVisible);
    }

    [Fact]
    public void AutoHideZero_NeverHidesOffer()
    {
        _settings.BubbleAutoHideSeconds = 0;
        ClipboardAssistantEngine engine = CreateEngine();
        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);

        _now += TimeSpan.FromHours(1);
        engine.Tick();

        Assert.True(engine.View.IsVisible);
    }

    [Fact]
    public void ViewVersion_IncreasesOnEveryChange()
    {
        ClipboardAssistantEngine engine = CreateEngine();
        var versions = new List<long>();
        engine.ViewChanged += v => versions.Add(v.Version);

        engine.OnClipboardText("Good morning everyone", ClipboardTrigger.Hotkey);
        engine.Dismiss();

        Assert.Equal(2, versions.Count);
        Assert.True(versions[1] > versions[0]);
    }

    [Fact]
    public void Preview_IsFlattenedAndMentionsTruncation()
    {
        ClipboardSnapshot s = ClipboardClassifier.Classify(new string('x', 3000), 1000);
        string preview = ClipboardAssistantEngine.Preview(s);
        Assert.Contains("…", preview);
        Assert.Contains("앞 1,000자만", preview);
    }
}
