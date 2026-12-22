using System.Security.Cryptography;
using System.Text;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Presenter;

public enum AppCategory
{
    Unknown = 0,
    PowerPoint = 1,
    CodeEditor = 2,
    Spreadsheet = 3,
    Browser = 4
}

public enum PresentationModeKind
{
    None = 0,
    Editing = 1,
    SlideShow = 2
}

public enum BriefingStyle
{
    ConciseSummary = 0,
    SpeakerScript = 1
}

/// <summary>
/// Immutable snapshot of the active application or PowerPoint slide used by Stage 5 Presenter.
/// </summary>
public sealed record AppContextSnapshot(
    AppCategory Category,
    string ProcessName,
    string ClassName,
    string WindowTitle,
    PxRect WindowBoundsPx,
    PresentationModeKind PptMode,
    string DocumentName,
    int SlideIndex,
    int SlideCount,
    string SlideTitle,
    string BodyText,
    string SpeakerNotes,
    bool UsedComExtraction,
    string ContentHash)
{
    public bool HasExtractedContent =>
        !string.IsNullOrWhiteSpace(SlideTitle) ||
        !string.IsNullOrWhiteSpace(BodyText) ||
        !string.IsNullOrWhiteSpace(SpeakerNotes);

    public string CacheKey(BriefingStyle style) =>
        $"{Category}|{(int)style}|{DocumentName}|{SlideIndex}|{ContentHash}";

    public static AppContextSnapshot Create(
        AppCategory category,
        string processName,
        string className,
        string windowTitle,
        PxRect windowBoundsPx,
        PresentationModeKind pptMode = PresentationModeKind.None,
        string documentName = "",
        int slideIndex = 0,
        int slideCount = 0,
        string slideTitle = "",
        string bodyText = "",
        string speakerNotes = "",
        bool usedComExtraction = false)
    {
        string normProc = (processName ?? string.Empty).Trim().ToLowerInvariant();
        string normClass = (className ?? string.Empty).Trim();
        string normTitle = (windowTitle ?? string.Empty).Trim();
        string normDoc = string.IsNullOrWhiteSpace(documentName) ? normTitle : documentName.Trim();
        string normSlideTitle = (slideTitle ?? string.Empty).Trim();
        string normBody = (bodyText ?? string.Empty).Trim();
        string normNotes = (speakerNotes ?? string.Empty).Trim();

        string hashInput = string.Join(
            '\x1F',
            ((int)category).ToString(),
            normDoc,
            slideIndex.ToString(),
            normSlideTitle,
            normBody,
            normNotes);

        string hash = ComputeShortHash(hashInput);

        return new AppContextSnapshot(
            Category: category,
            ProcessName: normProc,
            ClassName: normClass,
            WindowTitle: normTitle,
            WindowBoundsPx: windowBoundsPx,
            PptMode: pptMode,
            DocumentName: normDoc,
            SlideIndex: Math.Max(0, slideIndex),
            SlideCount: Math.Max(0, slideCount),
            SlideTitle: normSlideTitle,
            BodyText: normBody,
            SpeakerNotes: normNotes,
            UsedComExtraction: usedComExtraction,
            ContentHash: hash);
    }

    public static string ComputeShortHash(string text)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty));
        return Convert.ToHexString(bytes, 0, 8);
    }
}
