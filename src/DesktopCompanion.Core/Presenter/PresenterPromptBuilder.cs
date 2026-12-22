using System.Text;
using DesktopCompanion.Core.Assistant.Llm;
using DesktopCompanion.Core.Config;

namespace DesktopCompanion.Core.Presenter;

/// <summary>
/// Builds concise LLM requests and zero-key offline cue cards for active apps and PowerPoint slides.
/// </summary>
public static class PresenterPromptBuilder
{
    public static string BuildTitle(AppContextSnapshot ctx, BriefingStyle style)
    {
        if (ctx.Category == AppCategory.PowerPoint && ctx.SlideIndex > 0)
        {
            string countPart = ctx.SlideCount > 0 ? $"{ctx.SlideIndex}/{ctx.SlideCount}" : ctx.SlideIndex.ToString();
            string modeTag = ctx.PptMode == PresentationModeKind.SlideShow ? "발표" : "슬라이드";
            return style == BriefingStyle.SpeakerScript
                ? $"{modeTag} {countPart} · 발표 대본"
                : $"{modeTag} {countPart} · 핵심 요약";
        }

        string appLabel = ctx.Category switch
        {
            AppCategory.PowerPoint => "PowerPoint 해설",
            AppCategory.CodeEditor => "코드 에디터 해설",
            AppCategory.Spreadsheet => "Excel 해설",
            AppCategory.Browser => "웹 페이지 해설",
            _ => "현재 창 해설"
        };

        return style == BriefingStyle.SpeakerScript ? $"{appLabel} · 대본" : appLabel;
    }

    public static LlmRequest BuildLlmRequest(AppContextSnapshot ctx, BriefingStyle style, AiSettings ai)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ai);

        string lang = string.IsNullOrWhiteSpace(ai.ResponseLanguage) ? "ko" : ai.ResponseLanguage.Trim();
        int maxChars = Math.Clamp(ai.MaxInputChars, 500, 20000);

        string systemPrompt = style == BriefingStyle.SpeakerScript
            ? $"You are a sharp, calm desktop presentation coach. Reply ONLY in '{lang}'. " +
              "Write a natural spoken presenter script (2 to 4 crisp sentences, plain text, no markdown headings). " +
              "Prioritize speaker notes when provided, and keep timing smooth for a live audience."
            : $"You are a concise desktop presentation assistant. Reply ONLY in '{lang}'. " +
              "Summarize the current slide or active application in 3 short bullet lines (plain text, no markdown headings or bold markers). " +
              "Highlight the single most important takeaway first.";

        var sb = new StringBuilder();
        sb.AppendLine($"App: {ctx.Category} ({ctx.ProcessName})");
        if (!string.IsNullOrWhiteSpace(ctx.DocumentName))
        {
            sb.AppendLine($"Document: {ctx.DocumentName}");
        }

        if (ctx.SlideIndex > 0)
        {
            sb.AppendLine(ctx.SlideCount > 0 ? $"Slide: {ctx.SlideIndex} of {ctx.SlideCount}" : $"Slide: {ctx.SlideIndex}");
        }

        if (!string.IsNullOrWhiteSpace(ctx.SlideTitle))
        {
            sb.AppendLine($"Title: {ctx.SlideTitle}");
        }

        if (!string.IsNullOrWhiteSpace(ctx.BodyText))
        {
            sb.AppendLine("Content:");
            sb.AppendLine(Truncate(ctx.BodyText, maxChars / 2));
        }

        if (!string.IsNullOrWhiteSpace(ctx.SpeakerNotes))
        {
            sb.AppendLine("Speaker Notes:");
            sb.AppendLine(Truncate(ctx.SpeakerNotes, maxChars / 2));
        }

        string userContent = Truncate(sb.ToString().Trim(), maxChars);
        return new LlmRequest(
            SystemPrompt: systemPrompt,
            Messages: new[] { new LlmMessage(LlmRole.User, userContent) },
            MaxOutputTokens: 450,
            Temperature: style == BriefingStyle.SpeakerScript ? 0.45 : 0.25);
    }

    public static string BuildOfflineBriefing(AppContextSnapshot ctx, BriefingStyle style)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        var sb = new StringBuilder();

        if (ctx.Category == AppCategory.PowerPoint)
        {
            if (!string.IsNullOrWhiteSpace(ctx.SlideTitle))
            {
                sb.AppendLine(ctx.SlideTitle);
            }
            else if (!string.IsNullOrWhiteSpace(ctx.DocumentName))
            {
                sb.AppendLine(ctx.DocumentName);
            }

            if (style == BriefingStyle.SpeakerScript && !string.IsNullOrWhiteSpace(ctx.SpeakerNotes))
            {
                AppendCleanLines(sb, ctx.SpeakerNotes, maxLines: 6, maxChars: 520, bulletPrefix: false);
                return sb.ToString().Trim();
            }

            if (!string.IsNullOrWhiteSpace(ctx.BodyText))
            {
                AppendCleanLines(sb, ctx.BodyText, maxLines: 5, maxChars: 420, bulletPrefix: true);
            }

            if (!string.IsNullOrWhiteSpace(ctx.SpeakerNotes))
            {
                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.AppendLine("[발표자 노트]");
                AppendCleanLines(sb, ctx.SpeakerNotes, maxLines: 4, maxChars: 280, bulletPrefix: false);
            }

            if (sb.Length == 0)
            {
                sb.AppendLine("현재 슬라이드에서 추출된 텍스트가 없습니다.");
                sb.Append("발표자 노트나 텍스트 상자가 있는 슬라이드로 이동해 보세요.");
            }
            else
            {
                sb.AppendLine();
                sb.Append("(오프라인 큐카드 · Stage 4에서 API 키를 설정하면 AI 요약/대본을 제공합니다)");
            }

            return sb.ToString().Trim();
        }

        // CodeEditor / Spreadsheet / Browser offline summary
        if (!string.IsNullOrWhiteSpace(ctx.WindowTitle))
        {
            sb.AppendLine(ctx.WindowTitle);
        }

        if (!string.IsNullOrWhiteSpace(ctx.BodyText))
        {
            sb.AppendLine();
            AppendCleanLines(sb, ctx.BodyText, maxLines: 5, maxChars: 380, bulletPrefix: true);
        }
        else
        {
            sb.AppendLine();
            sb.AppendLine("현재 창에서 바로 읽을 수 있는 본문 텍스트가 제한적입니다.");
        }

        sb.AppendLine();
        sb.Append("(오프라인 요약 · Stage 4 AI 설정에서 API 키를 연결하면 해설이 고도화됩니다)");
        return sb.ToString().Trim();
    }

    private static void AppendCleanLines(StringBuilder sb, string text, int maxLines, int maxChars, bool bulletPrefix)
    {
        int writtenLines = 0;
        int writtenChars = 0;
        string[] rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', '\n').Split('\n');

        for (int i = 0; i < rawLines.Length && writtenLines < maxLines && writtenChars < maxChars; i++)
        {
            string line = rawLines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            int remaining = maxChars - writtenChars;
            if (line.Length > remaining)
            {
                line = line[..Math.Max(1, remaining - 1)].TrimEnd() + "…";
            }

            if (bulletPrefix && !line.StartsWith("•", StringComparison.Ordinal) && !line.StartsWith("-", StringComparison.Ordinal))
            {
                sb.Append("• ");
            }

            sb.AppendLine(line);
            writtenLines++;
            writtenChars += line.Length;
        }
    }

    private static string Truncate(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        return text[..Math.Max(1, maxChars)].TrimEnd() + "\n…(이하 생략)";
    }
}
