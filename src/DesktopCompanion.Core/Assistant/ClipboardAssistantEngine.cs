using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Config;

namespace DesktopCompanion.Core.Assistant;

public enum AssistantBubblePhase
{
    Hidden = 0,
    Offer = 1,
    Thinking = 2,
    Answer = 3,
    Error = 4,
    Notice = 5
}

public enum ClipboardTrigger
{
    /// <summary>WM_CLIPBOARDUPDATE; only acted on when <see cref="AiSettings.AutoAnalyzeClipboard"/> is on.</summary>
    ClipboardChanged = 0,

    /// <summary>Explicit Ctrl+Alt+A request; always answered with a bubble.</summary>
    Hotkey = 1
}

/// <summary>Reserved bubble button ids handled by the engine or forwarded to the host.</summary>
public static class AssistantButtonIds
{
    public const string CopyAnswer = "copyAnswer";
    public const string Retry = "retry";
    public const string Cancel = "cancel";
    public const string Back = "back";
    public const string OpenSettings = "openSettings";
    public const string Dismiss = "dismiss";
}

public sealed record BubbleButton(string Id, string Label, bool IsPrimary = false);

/// <summary>
/// Immutable description of what the speech bubble should show. The WPF window renders it as-is.
/// </summary>
public sealed record AssistantBubbleView(
    long Version,
    AssistantBubblePhase Phase,
    string Title,
    string Body,
    IReadOnlyList<BubbleButton> Buttons,
    ClipboardContentKind Kind = ClipboardContentKind.Empty)
{
    public static AssistantBubbleView Hidden { get; } =
        new(0, AssistantBubblePhase.Hidden, string.Empty, string.Empty, Array.Empty<BubbleButton>());

    public bool IsVisible => Phase != AssistantBubblePhase.Hidden;
}

/// <summary>
/// A button the engine cannot handle itself (copy to clipboard, open settings window).
/// </summary>
public sealed record AssistantCommand(string Id, string? Text);

/// <summary>
/// Platform-neutral Stage 4 state machine: clipboard text → (filter, classify, dedupe) → offer bubble with quick
/// actions → LLM call → answer / error bubble, with cancellation, supersession and hover-aware auto-hide.
/// Call all members from one thread (the WPF UI thread); awaited provider calls resume on that thread's context.
/// </summary>
public sealed class ClipboardAssistantEngine
{
    public const int MaxAnswerChars = 2000;
    public const int PreviewChars = 140;

    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MinAutoInterval = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan NoticeDuration = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan HoverGrace = TimeSpan.FromSeconds(3);
    private static readonly Regex MarkdownHeading = new(@"^\s{0,3}#{1,6}\s+", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex MarkdownBold = new(@"\*\*(.+?)\*\*", RegexOptions.Compiled);

    private readonly Func<AiSettings> _settings;
    private readonly Func<AiSettings, LlmProviderResolution> _resolveProvider;
    private readonly Func<DateTimeOffset> _clock;

    private ClipboardSnapshot? _snapshot;
    private AssistantAction? _lastAction;
    private string? _lastAnswer;
    private CancellationTokenSource? _inflight;
    private long _requestTicket;
    private long _version;
    private byte[]? _lastAutoHash;
    private DateTimeOffset _lastAutoAt = DateTimeOffset.MinValue;
    private bool _hovered;

    public ClipboardAssistantEngine(
        Func<AiSettings> settings,
        Func<AiSettings, LlmProviderResolution> resolveProvider,
        Func<DateTimeOffset>? clock = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _resolveProvider = resolveProvider ?? throw new ArgumentNullException(nameof(resolveProvider));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public AssistantBubbleView View { get; private set; } = AssistantBubbleView.Hidden;

    /// <summary>When the bubble hides itself; null while thinking or when auto-hide is off.</summary>
    public DateTimeOffset? AutoHideAt { get; private set; }

    public bool IsBusy => View.Phase == AssistantBubblePhase.Thinking;

    public ClipboardSnapshot? CurrentSnapshot => _snapshot;

    public event Action<AssistantBubbleView>? ViewChanged;

    public event Action<AssistantCommand>? CommandRequested;

    /// <summary>
    /// Feeds clipboard text. Returns true when a bubble was shown (offer or notice).
    /// Automatic triggers stay silent for empty, sensitive, duplicate or too-frequent content.
    /// </summary>
    public bool OnClipboardText(string? text, ClipboardTrigger trigger)
    {
        AiSettings settings = _settings();
        bool automatic = trigger == ClipboardTrigger.ClipboardChanged;

        if (automatic && (!settings.AutoAnalyzeClipboard || IsBusy))
        {
            return false;
        }

        ClipboardSnapshot snapshot = ClipboardClassifier.Classify(text, settings.MaxInputChars);
        if (snapshot.Kind == ClipboardContentKind.Empty)
        {
            if (!automatic)
            {
                ShowNotice("클립보드가 비어 있어요", "글자를 복사한 뒤 다시 불러 주세요.");
            }

            return !automatic;
        }

        // Scan the whole text, not just the part that would be sent.
        string? secret = SensitiveContentDetector.Detect(text);
        if (secret is not null)
        {
            if (!automatic)
            {
                ShowNotice("AI에 보내지 않았어요", $"{secret}(으)로 보이는 내용이 있어서 보내지 않았어요. 이런 내용은 PC 밖으로 나가지 않아요.");
            }

            return !automatic;
        }

        if (automatic)
        {
            DateTimeOffset now = _clock();
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(snapshot.Text));
            bool duplicate = _lastAutoHash is not null && hash.AsSpan().SequenceEqual(_lastAutoHash) && now - _lastAutoAt < DuplicateWindow;
            bool tooSoon = now - _lastAutoAt < MinAutoInterval;
            if (duplicate || tooSoon || snapshot.Text.Length < 2)
            {
                return false;
            }

            _lastAutoHash = hash;
            _lastAutoAt = now;
        }

        CancelInflight();
        _snapshot = snapshot;
        _lastAction = null;
        _lastAnswer = null;
        ShowOffer();
        return true;
    }

    /// <summary>Handles a bubble button press: a quick action id or one of <see cref="AssistantButtonIds"/>.</summary>
    public Task PressAsync(string buttonId)
    {
        switch (buttonId)
        {
            case AssistantButtonIds.Dismiss:
                Dismiss();
                return Task.CompletedTask;
            case AssistantButtonIds.Cancel:
                CancelInflight();
                ShowOffer();
                return Task.CompletedTask;
            case AssistantButtonIds.Back:
                ShowOffer();
                return Task.CompletedTask;
            case AssistantButtonIds.Retry:
                return _lastAction is null ? Task.CompletedTask : RunActionAsync(_lastAction);
            case AssistantButtonIds.CopyAnswer:
                CommandRequested?.Invoke(new AssistantCommand(buttonId, _lastAnswer));
                return Task.CompletedTask;
            case AssistantButtonIds.OpenSettings:
                CommandRequested?.Invoke(new AssistantCommand(buttonId, null));
                return Task.CompletedTask;
        }

        AssistantAction? action = AssistantActionCatalog.Find(buttonId);
        return action is null ? Task.CompletedTask : RunActionAsync(action);
    }

    public void Dismiss()
    {
        CancelInflight();
        _snapshot = null;
        _lastAction = null;
        _lastAnswer = null;
        _hovered = false;
        AutoHideAt = null;
        if (View.IsVisible)
        {
            Publish(AssistantBubbleView.Hidden with { Version = ++_version });
        }
    }

    /// <summary>The pointer is over the bubble: auto-hide waits until it leaves (plus a short grace).</summary>
    public void SetHovered(bool hovered)
    {
        _hovered = hovered;
        if (!hovered && AutoHideAt is DateTimeOffset at)
        {
            DateTimeOffset earliest = _clock() + HoverGrace;
            if (at < earliest)
            {
                AutoHideAt = earliest;
            }
        }
    }

    /// <summary>Call periodically (e.g. 4 Hz) to apply auto-hide.</summary>
    public void Tick()
    {
        if (AutoHideAt is DateTimeOffset at && !_hovered && View.IsVisible && _clock() >= at)
        {
            Dismiss();
        }
    }

    private async Task RunActionAsync(AssistantAction action)
    {
        ClipboardSnapshot? snapshot = _snapshot;
        if (snapshot is null)
        {
            return;
        }

        CancelInflight();
        var cts = new CancellationTokenSource();
        _inflight = cts;
        long ticket = ++_requestTicket;
        _lastAction = action;
        _lastAnswer = null;

        SetView(
            AssistantBubblePhase.Thinking,
            $"{action.Label} 중…",
            Preview(snapshot),
            new[] { new BubbleButton(AssistantButtonIds.Cancel, "취소") },
            autoHide: null);

        try
        {
            AiSettings settings = _settings();
            LlmProviderResolution resolution = _resolveProvider(settings);
            if (!resolution.IsReady)
            {
                ShowError(resolution.Error, resolution.Message);
                return;
            }

            LlmRequest request = AssistantPromptBuilder.Build(action, snapshot, settings.ResponseLanguage);
            LlmResult result;
            try
            {
                result = await resolution.Provider!.CompleteAsync(request, cts.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = LlmResult.Fail(LlmErrorKind.Network, ex.Message);
            }
            catch (OperationCanceledException)
            {
                result = LlmResult.Fail(LlmErrorKind.Cancelled);
            }

            if (ticket != _requestTicket || cts.IsCancellationRequested || result.Error == LlmErrorKind.Cancelled)
            {
                return; // superseded, cancelled or dismissed meanwhile
            }

            if (result.Success)
            {
                ShowAnswer(action, snapshot, CleanAnswer(result.Text));
            }
            else
            {
                ShowError(result.Error, FriendlyError(result));
            }
        }
        finally
        {
            if (ReferenceEquals(_inflight, cts))
            {
                _inflight = null;
            }

            cts.Dispose();
        }
    }

    private void ShowOffer()
    {
        ClipboardSnapshot? snapshot = _snapshot;
        if (snapshot is null)
        {
            Dismiss();
            return;
        }

        IReadOnlyList<AssistantAction> actions = AssistantActionCatalog.For(snapshot);
        var buttons = new List<BubbleButton>(actions.Count);
        for (int i = 0; i < actions.Count; i++)
        {
            buttons.Add(new BubbleButton(actions[i].Id, actions[i].Label, IsPrimary: i == 0));
        }

        SetView(AssistantBubblePhase.Offer, TitleFor(snapshot), Preview(snapshot), buttons, AutoHideSeconds());
    }

    private void ShowAnswer(AssistantAction action, ClipboardSnapshot snapshot, string answer)
    {
        _lastAnswer = answer;
        var buttons = new List<BubbleButton> { new(AssistantButtonIds.CopyAnswer, "답변 복사", IsPrimary: true) };
        foreach (AssistantAction other in AssistantActionCatalog.For(snapshot))
        {
            if (other.Id != action.Id && buttons.Count < 3)
            {
                buttons.Add(new BubbleButton(other.Id, other.Label));
            }
        }

        double? seconds = AutoHideSeconds();
        if (seconds is double s)
        {
            seconds = s + Math.Min(90.0, answer.Length / 12.0);
        }

        SetView(AssistantBubblePhase.Answer, action.Label, answer, buttons, seconds);
    }

    private void ShowError(LlmErrorKind kind, string message)
    {
        var buttons = new List<BubbleButton>();
        if (kind is LlmErrorKind.NotConfigured or LlmErrorKind.MissingApiKey or LlmErrorKind.Unauthorized)
        {
            buttons.Add(new BubbleButton(AssistantButtonIds.OpenSettings, "설정 열기", IsPrimary: true));
        }
        else if (_lastAction is not null)
        {
            buttons.Add(new BubbleButton(AssistantButtonIds.Retry, "다시 시도", IsPrimary: true));
        }

        if (_snapshot is not null)
        {
            buttons.Add(new BubbleButton(AssistantButtonIds.Back, "처음으로"));
        }

        SetView(AssistantBubblePhase.Error, "앗, 잘 안 됐어요", message, buttons, AutoHideSeconds());
    }

    /// <summary>Shows a short informational bubble with no buttons (e.g. "module enabled", "private content skipped").</summary>
    public void ShowNotice(string title, string body)
    {
        CancelInflight();
        _snapshot = null;
        SetView(AssistantBubblePhase.Notice, title, body, Array.Empty<BubbleButton>(), NoticeDuration.TotalSeconds);
    }

    private void SetView(AssistantBubblePhase phase, string title, string body, IReadOnlyList<BubbleButton> buttons, double? autoHide)
    {
        AutoHideAt = autoHide is double s && s > 0 ? _clock() + TimeSpan.FromSeconds(s) : null;
        Publish(new AssistantBubbleView(++_version, phase, title, body, buttons, _snapshot?.Kind ?? ClipboardContentKind.Empty));
    }

    private void Publish(AssistantBubbleView view)
    {
        View = view;
        ViewChanged?.Invoke(view);
    }

    private void CancelInflight()
    {
        if (_inflight is not null)
        {
            _requestTicket++;
            try
            {
                _inflight.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already finished.
            }

            _inflight = null;
        }
    }

    private double? AutoHideSeconds()
    {
        int seconds = _settings().BubbleAutoHideSeconds;
        return seconds > 0 ? seconds : null;
    }

    internal static string TitleFor(ClipboardSnapshot snapshot) => snapshot.Kind switch
    {
        ClipboardContentKind.Url => "링크를 복사했네요",
        ClipboardContentKind.ErrorLog => "에러 메시지를 복사했네요",
        ClipboardContentKind.Json => "JSON 데이터네요",
        ClipboardContentKind.Code => CodeLanguageName(snapshot.LanguageHint) is { } lang ? $"{lang} 코드를 복사했네요" : "코드를 복사했네요",
        ClipboardContentKind.Math => "계산식이네요",
        ClipboardContentKind.ForeignText => "외국어 글을 복사했네요",
        _ => "글을 복사했네요"
    };

    private static string? CodeLanguageName(string? hint) => hint switch
    {
        "python" => "Python",
        "csharp" => "C#",
        "javascript" => "JavaScript",
        "sql" => "SQL",
        "cpp" => "C/C++",
        "html" => "HTML",
        _ => null
    };

    internal static string Preview(ClipboardSnapshot snapshot)
    {
        string flat = Regex.Replace(snapshot.Text, @"\s+", " ").Trim();
        string preview = flat.Length <= PreviewChars ? flat : flat[..PreviewChars].TrimEnd() + "…";
        return snapshot.Truncated
            ? $"{preview}\n(길어서 앞 {snapshot.Text.Length:N0}자만 사용해요)"
            : preview;
    }

    internal static string CleanAnswer(string text)
    {
        string cleaned = MarkdownHeading.Replace(text.Trim(), string.Empty);
        cleaned = MarkdownBold.Replace(cleaned, "$1");
        return cleaned.Length <= MaxAnswerChars ? cleaned : cleaned[..MaxAnswerChars].TrimEnd() + "…";
    }

    /// <summary>User-facing Korean message for a failed completion (also used by the settings window's connection test).</summary>
    public static string FriendlyError(LlmResult result)
    {
        string baseMessage = result.Error switch
        {
            LlmErrorKind.Unauthorized => "API 키가 거절됐어요. 키가 맞는지, 결제·권한 설정이 되어 있는지 확인해 주세요.",
            LlmErrorKind.RateLimited => "요청이 너무 많거나 사용 한도에 닿았어요. 잠시 뒤에 다시 해 주세요.",
            LlmErrorKind.Timeout => "답이 너무 늦어서 기다리다 멈췄어요.",
            LlmErrorKind.Network => "AI 서버에 연결하지 못했어요. 인터넷 연결이나 엔드포인트 주소를 확인해 주세요.",
            LlmErrorKind.ServerError => "AI 서버 쪽에 문제가 있어요. 잠시 뒤에 다시 해 주세요.",
            LlmErrorKind.BadResponse => "AI 서버가 요청을 받지 않았어요. 모델 이름을 확인해 주세요.",
            _ => "알 수 없는 문제가 생겼어요."
        };

        return string.IsNullOrWhiteSpace(result.ErrorDetail) ? baseMessage : $"{baseMessage}\n({result.ErrorDetail})";
    }
}
