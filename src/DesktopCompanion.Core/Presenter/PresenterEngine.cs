using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Presenter;

public static class PresenterButtonIds
{
    public const string ToggleStyle = "presenter.toggleStyle";
    public const string SpeakToggle = "presenter.speakToggle";
    public const string Copy = "presenter.copy";
    public const string Dismiss = AssistantButtonIds.Dismiss;
}

/// <summary>
/// Platform-neutral Stage 5 presenter coordinator: manages briefing style, LRU slide caching,
/// LLM-to-offline fallback, bubble rendering state, and TTS narration requests.
/// </summary>
public sealed class PresenterEngine
{
    private readonly Func<PresenterSettings> _presenterSettings;
    private readonly Func<AiSettings> _aiSettings;
    private readonly Func<AiSettings, LlmProviderResolution> _resolveProvider;
    private readonly Func<bool> _isTtsEnabled;
    private readonly SlideBriefingCache _cache;

    private CancellationTokenSource? _activeCts;
    private AppContextSnapshot? _lastContext;
    private string? _lastAutoHash;
    private string _currentBody = string.Empty;
    private string _currentTitle = string.Empty;
    private BriefingStyle _style = BriefingStyle.ConciseSummary;
    private bool _ttsSpeaking;
    private bool _isVisible;
    private long _version;

    public event Action<AssistantBubbleView>? ViewChanged;

    public event Action<string>? SpeakRequested;

    public event Action? StopSpeechRequested;

    public event Action<string>? CopyRequested;

    public AppContextSnapshot? LastContext => _lastContext;

    public BriefingStyle Style => _style;

    public bool IsVisible => _isVisible;

    public int CacheCount => _cache.Count;

    public PresenterEngine(
        Func<PresenterSettings> presenterSettings,
        Func<AiSettings> aiSettings,
        Func<AiSettings, LlmProviderResolution> resolveProvider,
        Func<bool> isTtsEnabled,
        int cacheCapacity = SlideBriefingCache.DefaultCapacity)
    {
        _presenterSettings = presenterSettings ?? throw new ArgumentNullException(nameof(presenterSettings));
        _aiSettings = aiSettings ?? throw new ArgumentNullException(nameof(aiSettings));
        _resolveProvider = resolveProvider ?? throw new ArgumentNullException(nameof(resolveProvider));
        _isTtsEnabled = isTtsEnabled ?? throw new ArgumentNullException(nameof(isTtsEnabled));
        _cache = new SlideBriefingCache(cacheCapacity);
    }

    public async Task ExplainAsync(AppContextSnapshot ctx, bool isAutoTrigger, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (isAutoTrigger &&
            _isVisible &&
            string.Equals(_lastAutoHash, ctx.ContentHash, StringComparison.Ordinal))
        {
            return;
        }

        _lastContext = ctx;
        if (isAutoTrigger)
        {
            _lastAutoHash = ctx.ContentHash;
        }

        CancelPendingRequest();
        CancellationTokenSource requestCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _activeCts = requestCts;

        string title = PresenterPromptBuilder.BuildTitle(ctx, _style);
        string cacheKey = ctx.CacheKey(_style);

        if (_cache.TryGet(cacheKey, out CachedBriefing cached))
        {
            PublishAnswer(cached.Title, cached.Body, speakIfEnabled: isAutoTrigger || _isTtsEnabled());
            return;
        }

        AiSettings ai = _aiSettings();
        LlmProviderResolution resolution = _resolveProvider(ai);

        if (!resolution.IsReady || resolution.Provider is null)
        {
            string offlineBody = PresenterPromptBuilder.BuildOfflineBriefing(ctx, _style);
            _cache.Set(cacheKey, new CachedBriefing(title, offlineBody, IsOfflineFallback: true, DateTimeOffset.UtcNow));
            PublishAnswer(title, offlineBody, speakIfEnabled: _isTtsEnabled());
            return;
        }

        PublishThinking(title, "현재 화면 내용을 분석하고 있어요…");

        LlmResult result;
        try
        {
            LlmRequest req = PresenterPromptBuilder.BuildLlmRequest(ctx, _style, ai);
            result = await resolution.Provider.CompleteAsync(req, requestCts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (requestCts.IsCancellationRequested || !ReferenceEquals(_activeCts, requestCts))
        {
            return;
        }

        if (result.Success && !string.IsNullOrWhiteSpace(result.Text))
        {
            string clean = result.Text.Trim();
            _cache.Set(cacheKey, new CachedBriefing(title, clean, IsOfflineFallback: false, DateTimeOffset.UtcNow));
            PublishAnswer(title, clean, speakIfEnabled: _isTtsEnabled());
            return;
        }

        if (result.Error == LlmErrorKind.Cancelled)
        {
            return;
        }

        // Graceful fallback to offline cue card so presenters are never left staring at an empty error.
        string fallback = PresenterPromptBuilder.BuildOfflineBriefing(ctx, _style);
        PublishAnswer(title, fallback, speakIfEnabled: _isTtsEnabled());
    }

    public async Task HandleButtonAsync(string buttonId, CancellationToken cancellationToken = default)
    {
        switch (buttonId)
        {
            case PresenterButtonIds.Dismiss:
                Dismiss();
                return;

            case PresenterButtonIds.Copy:
                if (!string.IsNullOrWhiteSpace(_currentBody))
                {
                    CopyRequested?.Invoke(_currentBody);
                }

                return;

            case PresenterButtonIds.SpeakToggle:
                if (_ttsSpeaking)
                {
                    _ttsSpeaking = false;
                    StopSpeechRequested?.Invoke();
                    RepublishCurrent();
                }
                else if (!string.IsNullOrWhiteSpace(_currentBody))
                {
                    _ttsSpeaking = true;
                    SpeakRequested?.Invoke(_currentBody);
                    RepublishCurrent();
                }

                return;

            case PresenterButtonIds.ToggleStyle:
                _style = _style == BriefingStyle.ConciseSummary
                    ? BriefingStyle.SpeakerScript
                    : BriefingStyle.ConciseSummary;
                if (_lastContext is not null)
                {
                    await ExplainAsync(_lastContext, isAutoTrigger: false, cancellationToken);
                }

                return;
        }
    }

    public void SetTtsSpeaking(bool speaking)
    {
        if (_ttsSpeaking == speaking)
        {
            return;
        }

        _ttsSpeaking = speaking;
        if (_isVisible)
        {
            RepublishCurrent();
        }
    }

    public void Dismiss()
    {
        CancelPendingRequest();
        _isVisible = false;
        _lastAutoHash = null;
        if (_ttsSpeaking)
        {
            _ttsSpeaking = false;
            StopSpeechRequested?.Invoke();
        }

        ViewChanged?.Invoke(AssistantBubbleView.Hidden);
    }

    public void ClearCache() => _cache.Clear();

    private void PublishThinking(string title, string body)
    {
        _currentTitle = title;
        _currentBody = body;
        _isVisible = true;
        _version++;
        ViewChanged?.Invoke(new AssistantBubbleView(
            _version,
            AssistantBubblePhase.Thinking,
            title,
            body,
            new[]
            {
                new BubbleButton(PresenterButtonIds.Dismiss, "취소")
            }));
    }

    private void PublishAnswer(string title, string body, bool speakIfEnabled)
    {
        _currentTitle = title;
        _currentBody = body;
        _isVisible = true;
        RepublishCurrent();

        if (speakIfEnabled && !string.IsNullOrWhiteSpace(body))
        {
            _ttsSpeaking = true;
            SpeakRequested?.Invoke(body);
            RepublishCurrent();
        }
    }

    private void RepublishCurrent()
    {
        _version++;
        string styleLabel = _style == BriefingStyle.ConciseSummary ? "발표 대본" : "핵심 요약";
        string speakLabel = _ttsSpeaking ? "⏹ 중지" : "🔊 읽기";

        var buttons = new[]
        {
            new BubbleButton(PresenterButtonIds.ToggleStyle, styleLabel, IsPrimary: true),
            new BubbleButton(PresenterButtonIds.SpeakToggle, speakLabel),
            new BubbleButton(PresenterButtonIds.Copy, "복사")
        };

        ViewChanged?.Invoke(new AssistantBubbleView(
            _version,
            AssistantBubblePhase.Answer,
            _currentTitle,
            _currentBody,
            buttons));
    }

    private void CancelPendingRequest()
    {
        CancellationTokenSource? prev = _activeCts;
        _activeCts = null;
        if (prev is null)
        {
            return;
        }

        try
        {
            prev.Cancel();
            prev.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
