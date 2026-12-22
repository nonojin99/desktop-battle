using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Presenter;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class PresenterEngineTests
{
    private sealed class CountingFakeProvider : ILlmProvider
    {
        public int CallCount { get; private set; }
        public LlmResult NextResult { get; set; } = LlmResult.Ok("핵심 요약 결과입니다.");
        public string ProviderId => "fake";
        public string Model => "fake-1";

        public Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(NextResult);
        }
    }

    private static AppContextSnapshot SampleSlide(int index = 1, string title = "아키텍처 개요") =>
        AppContextSnapshot.Create(
            AppCategory.PowerPoint,
            "powerpnt",
            "screenClass",
            "Deck.pptx",
            new PxRect(0, 0, 1920, 1080),
            PresentationModeKind.SlideShow,
            documentName: "Deck.pptx",
            slideIndex: index,
            slideCount: 10,
            slideTitle: title,
            bodyText: "• 모듈화 구조\n• 저부하 오버레이",
            speakerNotes: "먼저 전체 구조를 1분 안에 소개합니다.",
            usedComExtraction: true);

    [Fact]
    public async Task ExplainAsync_CachesLlmResultAndAvoidsDuplicateCalls()
    {
        var provider = new CountingFakeProvider();
        var views = new List<AssistantBubbleView>();
        var engine = new PresenterEngine(
            () => new PresenterSettings(),
            () => new AiSettings { Provider = "fake" },
            _ => LlmProviderResolution.Ready(provider),
            () => false);
        engine.ViewChanged += views.Add;

        AppContextSnapshot slide = SampleSlide();
        await engine.ExplainAsync(slide, isAutoTrigger: false);
        await engine.ExplainAsync(slide, isAutoTrigger: false);

        Assert.Equal(1, provider.CallCount);
        Assert.Equal(1, engine.CacheCount);
        Assert.Equal(AssistantBubblePhase.Answer, views[^1].Phase);
        Assert.Equal("핵심 요약 결과입니다.", views[^1].Body);
    }

    [Fact]
    public async Task ExplainAsync_WithoutApiKey_FallsBackToOfflineCueCard()
    {
        var views = new List<AssistantBubbleView>();
        var engine = new PresenterEngine(
            () => new PresenterSettings(),
            () => new AiSettings { Provider = "none" },
            _ => LlmProviderResolution.Failed(LlmErrorKind.NotConfigured, "미설정"),
            () => false);
        engine.ViewChanged += views.Add;

        await engine.ExplainAsync(SampleSlide(), isAutoTrigger: false);

        Assert.True(engine.IsVisible);
        Assert.Equal(AssistantBubblePhase.Answer, views[^1].Phase);
        Assert.Contains("아키텍처 개요", views[^1].Body);
        Assert.Contains("발표자 노트", views[^1].Body);
        Assert.Contains("오프라인 큐카드", views[^1].Body);
    }

    [Fact]
    public async Task HandleButtonAsync_TogglesStyleAndSpeakerScriptUsesNotes()
    {
        var engine = new PresenterEngine(
            () => new PresenterSettings(),
            () => new AiSettings { Provider = "none" },
            _ => LlmProviderResolution.Failed(LlmErrorKind.NotConfigured, "미설정"),
            () => false);

        AssistantBubbleView? last = null;
        string? spoken = null;
        bool stopped = false;
        engine.ViewChanged += v => last = v;
        engine.SpeakRequested += t => spoken = t;
        engine.StopSpeechRequested += () => stopped = true;

        await engine.ExplainAsync(SampleSlide(), isAutoTrigger: false);
        await engine.HandleButtonAsync(PresenterButtonIds.ToggleStyle);

        Assert.Equal(BriefingStyle.SpeakerScript, engine.Style);
        Assert.NotNull(last);
        Assert.Contains("먼저 전체 구조를 1분 안에 소개합니다.", last!.Body);

        await engine.HandleButtonAsync(PresenterButtonIds.SpeakToggle);
        Assert.NotNull(spoken);

        await engine.HandleButtonAsync(PresenterButtonIds.SpeakToggle);
        Assert.True(stopped);

        await engine.HandleButtonAsync(PresenterButtonIds.Dismiss);
        Assert.False(engine.IsVisible);
    }
}
