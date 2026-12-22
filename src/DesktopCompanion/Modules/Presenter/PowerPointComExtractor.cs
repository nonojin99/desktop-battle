using System.Runtime.InteropServices;
using System.Text;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Presenter;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Modules.Presenter;

/// <summary>
/// Zero-PIA late-bound COM extractor for Microsoft PowerPoint (both Slide Show and Normal Edit views).
/// MUST run on an STA thread (<see cref="StaComRunner"/>). Deterministically releases every acquired
/// COM RCW in reverse order via <see cref="Marshal.FinalReleaseComObject"/> to prevent stuck POWERPNT.EXE.
/// </summary>
internal static class PowerPointComExtractor
{
    private const int MaxTableCells = 30;
    private static readonly int[] RetryDelaysMs = { 50, 100, 200 };

    public static AppContextSnapshot? TryExtract(WindowSnapshot window, PresentationModeKind hintMode)
    {
        for (int attempt = 0; attempt <= RetryDelaysMs.Length; attempt++)
        {
            try
            {
                return TryExtractOnce(window, hintMode);
            }
            catch (COMException ex) when (
                ex.ErrorCode == ComNative.RPC_E_CALL_REJECTED ||
                ex.ErrorCode == ComNative.RPC_E_SERVERCALL_RETRYLATER)
            {
                if (attempt >= RetryDelaysMs.Length)
                {
                    return null;
                }

                Thread.Sleep(RetryDelaysMs[attempt]);
            }
            catch (Exception ex)
            {
                Log.Warn($"PowerPoint COM extraction failed: {ex.Message}");
                return null;
            }
        }

        return null;
    }

    private static AppContextSnapshot? TryExtractOnce(WindowSnapshot window, PresentationModeKind hintMode)
    {
        if (ComNative.CLSIDFromProgID("PowerPoint.Application", out Guid clsid) != ComNative.S_OK)
        {
            return null;
        }

        int hr = ComNative.GetActiveObject(ref clsid, 0, out object? rawApp);
        if (hr != ComNative.S_OK || rawApp is null)
        {
            // MK_E_UNAVAILABLE (not running or UAC elevation mismatch) -> fall back cleanly to UIA.
            return null;
        }

        var rcws = new Stack<object>(64);
        object Track(object obj)
        {
            if (obj is not null && Marshal.IsComObject(obj))
            {
                rcws.Push(obj);
            }

            return obj!;
        }

        try
        {
            dynamic pptApp = Track(rawApp);
            object? slideObj = null;
            PresentationModeKind actualMode = hintMode;

            // 1. Prefer active Slide Show window (1-based COM collection).
            try
            {
                object? ssWinsObj = pptApp.SlideShowWindows;
                if (ssWinsObj is not null)
                {
                    dynamic ssWins = Track(ssWinsObj);
                    int ssCount = (int)ssWins.Count;
                    if (ssCount > 0)
                    {
                        dynamic ssWin = Track((object)ssWins[1]);
                        dynamic ssView = Track((object)ssWin.View);
                        slideObj = Track((object)ssView.Slide);
                        actualMode = PresentationModeKind.SlideShow;
                    }
                }
            }
            catch
            {
                // Fall through to ActiveWindow below.
            }

            // 2. Normal Edit view fallback.
            if (slideObj is null)
            {
                object? activeWinObj = pptApp.ActiveWindow;
                if (activeWinObj is not null)
                {
                    dynamic activeWin = Track(activeWinObj);
                    object? viewObj = activeWin.View;
                    if (viewObj is not null)
                    {
                        dynamic view = Track(viewObj);
                        slideObj = Track((object)view.Slide);
                        if (actualMode == PresentationModeKind.None)
                        {
                            actualMode = PresentationModeKind.Editing;
                        }
                    }
                }
            }

            if (slideObj is null)
            {
                return null;
            }

            dynamic slide = slideObj;
            int slideIndex = 0;
            try
            {
                slideIndex = (int)slide.SlideIndex;
            }
            catch
            {
            }

            string docName = window.Title;
            int slideCount = 0;
            try
            {
                object? presObj = pptApp.ActivePresentation;
                if (presObj is not null)
                {
                    dynamic pres = Track(presObj);
                    string? name = (string?)pres.Name;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        docName = name;
                    }

                    object? slidesObj = pres.Slides;
                    if (slidesObj is not null)
                    {
                        dynamic slides = Track(slidesObj);
                        slideCount = (int)slides.Count;
                    }
                }
            }
            catch
            {
            }

            string slideTitle = string.Empty;
            var bodyBuilder = new StringBuilder();
            int tableCellsExtracted = 0;

            try
            {
                object? shapesObj = slide.Shapes;
                if (shapesObj is not null)
                {
                    dynamic shapes = Track(shapesObj);
                    int shapeCount = (int)shapes.Count;
                    for (int i = 1; i <= shapeCount; i++)
                    {
                        object? shapeObj = shapes[i];
                        if (shapeObj is null)
                        {
                            continue;
                        }

                        dynamic shape = Track(shapeObj);
                        bool isTitlePlaceholder = false;
                        try
                        {
                            if ((int)shape.Type == ComNative.MsoPlaceholder)
                            {
                                object? pfObj = shape.PlaceholderFormat;
                                if (pfObj is not null)
                                {
                                    dynamic pf = Track(pfObj);
                                    int pfType = (int)pf.Type;
                                    isTitlePlaceholder =
                                        pfType == ComNative.PpPlaceholderTitle ||
                                        pfType == ComNative.PpPlaceholderCenterTitle;
                                }
                            }
                        }
                        catch
                        {
                        }

                        try
                        {
                            if ((int)shape.HasTextFrame == ComNative.MsoTrue)
                            {
                                object? tfObj = shape.TextFrame;
                                if (tfObj is not null)
                                {
                                    dynamic tf = Track(tfObj);
                                    if ((int)tf.HasText == ComNative.MsoTrue)
                                    {
                                        object? trObj = tf.TextRange;
                                        if (trObj is not null)
                                        {
                                            dynamic tr = Track(trObj);
                                            string text = ((string?)tr.Text ?? string.Empty).Trim();
                                            if (text.Length > 0)
                                            {
                                                if (isTitlePlaceholder && slideTitle.Length == 0)
                                                {
                                                    slideTitle = text.Replace('\r', ' ').Replace('\v', ' ').Trim();
                                                }
                                                else
                                                {
                                                    bodyBuilder.AppendLine(text);
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch
                        {
                        }

                        if (tableCellsExtracted < MaxTableCells)
                        {
                            Func<object, object> trackFn = Track;
                            tableCellsExtracted += TryAppendTableText(shape, bodyBuilder, MaxTableCells - tableCellsExtracted, trackFn);
                        }
                    }
                }
            }
            catch
            {
            }

            Func<object, object> notesTrackFn = Track;
            string notes = ExtractSpeakerNotes(slide, notesTrackFn);

            return AppContextSnapshot.Create(
                category: AppCategory.PowerPoint,
                processName: window.ProcessName,
                className: window.ClassName,
                windowTitle: window.Title,
                windowBoundsPx: window.BoundsPx,
                pptMode: actualMode,
                documentName: docName,
                slideIndex: slideIndex,
                slideCount: slideCount,
                slideTitle: slideTitle,
                bodyText: bodyBuilder.ToString(),
                speakerNotes: notes,
                usedComExtraction: true);
        }
        finally
        {
            while (rcws.Count > 0)
            {
                object rcw = rcws.Pop();
                try
                {
                    if (Marshal.IsComObject(rcw))
                    {
                        Marshal.FinalReleaseComObject(rcw);
                    }
                }
                catch
                {
                }
            }
        }
    }

    private static int TryAppendTableText(dynamic shape, StringBuilder sb, int remainingBudget, Func<object, object> track)
    {
        int added = 0;
        try
        {
            if ((int)shape.HasTable != ComNative.MsoTrue)
            {
                return 0;
            }

            object? tableObj = shape.Table;
            if (tableObj is null)
            {
                return 0;
            }

            dynamic table = track(tableObj);
            int rows = (int)table.Rows.Count;
            int cols = (int)table.Columns.Count;
            for (int r = 1; r <= rows && added < remainingBudget; r++)
            {
                var rowParts = new List<string>(cols);
                for (int c = 1; c <= cols && added < remainingBudget; c++)
                {
                    object? cellObj = table.Cell(r, c);
                    if (cellObj is null) continue;
                    dynamic cell = track(cellObj);
                    object? csObj = cell.Shape;
                    if (csObj is null) continue;
                    dynamic cs = track(csObj);
                    if ((int)cs.HasTextFrame != ComNative.MsoTrue) continue;
                    object? tfObj = cs.TextFrame;
                    if (tfObj is null) continue;
                    dynamic tf = track(tfObj);
                    if ((int)tf.HasText != ComNative.MsoTrue) continue;
                    object? trObj = tf.TextRange;
                    if (trObj is null) continue;
                    dynamic tr = track(trObj);
                    string cellText = ((string?)tr.Text ?? string.Empty).Replace('\r', ' ').Trim();
                    if (cellText.Length > 0)
                    {
                        rowParts.Add(cellText);
                        added++;
                    }
                }

                if (rowParts.Count > 0)
                {
                    sb.AppendLine(string.Join(" | ", rowParts));
                }
            }
        }
        catch
        {
        }

        return added;
    }

    private static string ExtractSpeakerNotes(dynamic slide, Func<object, object> track)
    {
        var sb = new StringBuilder();
        try
        {
            object? notesPageObj = slide.NotesPage;
            if (notesPageObj is null)
            {
                return string.Empty;
            }

            dynamic notesPage = track(notesPageObj);
            object? shapesObj = notesPage.Shapes;
            if (shapesObj is null)
            {
                return string.Empty;
            }

            dynamic shapes = track(shapesObj);
            int count = (int)shapes.Count;
            for (int i = 1; i <= count; i++)
            {
                object? shapeObj = shapes[i];
                if (shapeObj is null) continue;
                dynamic shape = track(shapeObj);

                try
                {
                    if ((int)shape.Type != ComNative.MsoPlaceholder) continue;
                    object? pfObj = shape.PlaceholderFormat;
                    if (pfObj is null) continue;
                    dynamic pf = track(pfObj);
                    if ((int)pf.Type != ComNative.PpPlaceholderBody) continue;
                    if ((int)shape.HasTextFrame != ComNative.MsoTrue) continue;
                    object? tfObj = shape.TextFrame;
                    if (tfObj is null) continue;
                    dynamic tf = track(tfObj);
                    if ((int)tf.HasText != ComNative.MsoTrue) continue;
                    object? trObj = tf.TextRange;
                    if (trObj is null) continue;
                    dynamic tr = track(trObj);
                    string text = ((string?)tr.Text ?? string.Empty).Trim();
                    if (text.Length > 0)
                    {
                        sb.AppendLine(text);
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return sb.ToString().Trim();
    }
}
