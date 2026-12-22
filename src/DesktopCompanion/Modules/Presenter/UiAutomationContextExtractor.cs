using System.Diagnostics;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Presenter;

namespace DesktopCompanion.Modules.Presenter;

/// <summary>
/// Bounded UI Automation text extractor used as a fallback for PowerPoint (web/elevated/protected view)
/// and as the primary context source for VS Code, Excel, and browsers. Zero external NuGet packages.
/// </summary>
internal static class UiAutomationContextExtractor
{
    private const int MaxDepth = 5;
    private const int MaxNodes = 120;
    private const int BudgetMs = 250;
    private const int MaxOutputChars = 2400;

    public static AppContextSnapshot TryExtract(
        WindowSnapshot window,
        AppCategory category,
        PresentationModeKind pptMode)
    {
        var body = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sw = Stopwatch.StartNew();
        int visited = 0;

        try
        {
            AutomationElement? root = AutomationElement.FromHandle(window.Hwnd);
            if (root is not null)
            {
                var stack = new Stack<(AutomationElement Element, int Depth)>();
                stack.Push((root, 0));

                while (stack.Count > 0 && visited < MaxNodes && sw.ElapsedMilliseconds < BudgetMs && body.Length < MaxOutputChars)
                {
                    (AutomationElement el, int depth) = stack.Pop();
                    visited++;

                    try
                    {
                        ControlType? ct = el.Current.ControlType;
                        if (ct == ControlType.Text || ct == ControlType.Edit || ct == ControlType.Document)
                        {
                            string snippet = TryReadElementText(el, ct);
                            if (snippet.Length >= 3 && seen.Add(snippet))
                            {
                                body.AppendLine(snippet);
                            }
                        }

                        if (depth < MaxDepth)
                        {
                            AutomationElement? child = TreeWalker.ControlViewWalker.GetFirstChild(el);
                            int childCount = 0;
                            while (child is not null && childCount < 24 && stack.Count < MaxNodes)
                            {
                                stack.Push((child, depth + 1));
                                child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                                childCount++;
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
            // UIA access denied or window disappeared; fall back gracefully to title only.
        }

        string text = body.ToString().Trim();
        if (text.Length > MaxOutputChars)
        {
            text = text[..MaxOutputChars];
        }

        return AppContextSnapshot.Create(
            category: category,
            processName: window.ProcessName,
            className: window.ClassName,
            windowTitle: window.Title,
            windowBoundsPx: window.BoundsPx,
            pptMode: pptMode,
            documentName: window.Title,
            bodyText: text,
            usedComExtraction: false);
    }

    private static string TryReadElementText(AutomationElement el, ControlType ct)
    {
        try
        {
            if (el.TryGetCurrentPattern(TextPattern.Pattern, out object? tpObj) && tpObj is TextPattern tp)
            {
                TextPatternRange[] selection = tp.GetSelection();
                if (selection.Length > 0)
                {
                    string selected = (selection[0].GetText(600) ?? string.Empty).Trim();
                    if (selected.Length >= 3)
                    {
                        return selected;
                    }
                }

                if (ct == ControlType.Document)
                {
                    string docText = (tp.DocumentRange.GetText(900) ?? string.Empty).Trim();
                    if (docText.Length >= 3)
                    {
                        return docText;
                    }
                }
            }

            if (el.TryGetCurrentPattern(ValuePattern.Pattern, out object? vpObj) && vpObj is ValuePattern vp)
            {
                string val = (vp.Current.Value ?? string.Empty).Trim();
                if (val.Length >= 3)
                {
                    return val.Length > 300 ? val[..300] : val;
                }
            }

            string name = (el.Current.Name ?? string.Empty).Trim();
            return name.Length > 300 ? name[..300] : name;
        }
        catch
        {
            return string.Empty;
        }
    }
}
