using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Presenter;

/// <summary>
/// Classifies foreground Win32 windows into watched Stage 5 presenter app categories
/// while filtering out own-process windows, desktop shell chrome, and incognito browsers.
/// </summary>
public static class AppCategoryClassifier
{
    private static readonly string[] IncognitoTokens =
    {
        "inprivate",
        "incognito",
        "시크릿",
        "private browsing"
    };

    private static readonly string[] IgnoredProcesses =
    {
        "desktopcompanion",
        "explorer"
    };

    private static readonly string[] IgnoredClasses =
    {
        "shell_traywnd",
        "shell_secondarytraywnd",
        "progman",
        "workerw"
    };

    public static AppCategory Classify(
        WindowSnapshot? window,
        PresenterSettings settings,
        out PresentationModeKind pptMode)
    {
        pptMode = PresentationModeKind.None;

        if (window is null || window.IsMinimized || window.BoundsPx.IsEmpty)
        {
            return AppCategory.Unknown;
        }

        string proc = (window.ProcessName ?? string.Empty).Trim().ToLowerInvariant();
        string cls = (window.ClassName ?? string.Empty).Trim();
        string title = (window.Title ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(proc))
        {
            return AppCategory.Unknown;
        }

        for (int i = 0; i < IgnoredProcesses.Length; i++)
        {
            if (proc.Equals(IgnoredProcesses[i], StringComparison.OrdinalIgnoreCase))
            {
                return AppCategory.Unknown;
            }
        }

        for (int i = 0; i < IgnoredClasses.Length; i++)
        {
            if (cls.Equals(IgnoredClasses[i], StringComparison.OrdinalIgnoreCase))
            {
                return AppCategory.Unknown;
            }
        }

        if (!IsWatchedProcess(proc, settings.WatchedApps))
        {
            return AppCategory.Unknown;
        }

        if (proc.Contains("powerpnt", StringComparison.OrdinalIgnoreCase))
        {
            pptMode = cls.Equals("screenClass", StringComparison.OrdinalIgnoreCase)
                ? PresentationModeKind.SlideShow
                : PresentationModeKind.Editing;
            return AppCategory.PowerPoint;
        }

        if (proc.Equals("code", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("devenv", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("cursor", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("rider64", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("notepad++", StringComparison.OrdinalIgnoreCase))
        {
            return AppCategory.CodeEditor;
        }

        if (proc.Contains("excel", StringComparison.OrdinalIgnoreCase))
        {
            return AppCategory.Spreadsheet;
        }

        if (proc.Equals("msedge", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("chrome", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("firefox", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("whale", StringComparison.OrdinalIgnoreCase) ||
            proc.Equals("brave", StringComparison.OrdinalIgnoreCase))
        {
            if (settings.ExcludeIncognitoTitles && IsIncognitoTitle(title))
            {
                return AppCategory.Unknown;
            }

            return AppCategory.Browser;
        }

        return AppCategory.Unknown;
    }

    public static bool IsPowerPointWindow(WindowSnapshot? window) =>
        window is not null &&
        !string.IsNullOrWhiteSpace(window.ProcessName) &&
        window.ProcessName.Contains("powerpnt", StringComparison.OrdinalIgnoreCase);

    public static bool IsPowerPointSlideShow(WindowSnapshot? window) =>
        IsPowerPointWindow(window) &&
        window!.ClassName.Equals("screenClass", StringComparison.OrdinalIgnoreCase);

    public static bool IsIncognitoTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        for (int i = 0; i < IncognitoTokens.Length; i++)
        {
            if (title.Contains(IncognitoTokens[i], StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsWatchedProcess(string normalizedProcess, List<string>? watchedApps)
    {
        if (watchedApps is null || watchedApps.Count == 0)
        {
            return true;
        }

        for (int i = 0; i < watchedApps.Count; i++)
        {
            string entry = (watchedApps[i] ?? string.Empty).Trim();
            if (entry.Length == 0)
            {
                continue;
            }

            if (normalizedProcess.Equals(entry, StringComparison.OrdinalIgnoreCase) ||
                normalizedProcess.Contains(entry, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
