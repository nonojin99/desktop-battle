namespace DesktopCompanion.Core.Assistant;

/// <summary>
/// One clickable quick action in the speech bubble. <see cref="Instruction"/> is the English
/// task description given to the LLM; the reply language comes from settings.
/// </summary>
public sealed record AssistantAction(string Id, string Label, string Instruction);

/// <summary>
/// Maps a clipboard kind to at most <see cref="MaxActions"/> quick actions.
/// </summary>
public static class AssistantActionCatalog
{
    public const int MaxActions = 3;

    public static readonly AssistantAction Summarize = new(
        "summarize", "요약",
        "Summarize the clipboard text in 3 short bullet points.");

    public static readonly AssistantAction Translate = new(
        "translate", "번역",
        "Translate the clipboard text into {target}. Output only the translation.");

    public static readonly AssistantAction Explain = new(
        "explain", "쉽게 설명",
        "Explain what the clipboard text means in plain words, as if to a curious friend.");

    public static readonly AssistantAction AnalyzeError = new(
        "analyzeError", "에러 분석",
        "This is an error message or stack trace. Name the most likely cause and give up to 3 concrete fix steps.");

    public static readonly AssistantAction ExplainCode = new(
        "explainCode", "코드 설명",
        "Explain what this code does, step by step, in at most 5 short lines.");

    public static readonly AssistantAction ReviewCode = new(
        "reviewCode", "코드 리뷰",
        "Review this code. List up to 3 real bugs or risks, most important first. Say so if you find none.");

    public static readonly AssistantAction ExplainJson = new(
        "explainJson", "구조 설명",
        "Describe the structure of this JSON: top-level keys, what they seem to hold, and anything odd.");

    public static readonly AssistantAction SolveMath = new(
        "solveMath", "계산",
        "Evaluate this arithmetic expression. Show the result first, then one line of working.");

    public static readonly AssistantAction InspectUrl = new(
        "inspectUrl", "주소 살펴보기",
        "Look only at this URL string (do not claim to have opened it). Say which site it points to, what the path suggests, and flag signs of phishing such as look-alike domains.");

    private static readonly AssistantAction[] All =
    {
        Summarize, Translate, Explain, AnalyzeError, ExplainCode, ReviewCode, ExplainJson, SolveMath, InspectUrl
    };

    /// <summary>
    /// Returns the quick actions for a snapshot, most useful first. Empty for <see cref="ClipboardContentKind.Empty"/>.
    /// </summary>
    public static IReadOnlyList<AssistantAction> For(ClipboardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        AssistantAction[] actions = snapshot.Kind switch
        {
            ClipboardContentKind.Url => new[] { InspectUrl },
            ClipboardContentKind.ErrorLog => new[] { AnalyzeError, Explain, Translate },
            ClipboardContentKind.Json => new[] { ExplainJson, Summarize },
            ClipboardContentKind.Code => new[] { ExplainCode, ReviewCode },
            ClipboardContentKind.Math => new[] { SolveMath },
            ClipboardContentKind.ForeignText => new[] { Translate, Summarize, Explain },
            ClipboardContentKind.KoreanText => new[] { Summarize, Explain, Translate },
            ClipboardContentKind.PlainText => new[] { Explain, Summarize },
            _ => Array.Empty<AssistantAction>()
        };

        return actions.Length <= MaxActions ? actions : actions[..MaxActions];
    }

    public static AssistantAction? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        for (int i = 0; i < All.Length; i++)
        {
            if (string.Equals(All[i].Id, id, StringComparison.Ordinal))
            {
                return All[i];
            }
        }

        return null;
    }
}
