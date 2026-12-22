using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Presenter;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class AppCategoryClassifierTests
{
    private static WindowSnapshot MakeWindow(string process, string className, string title, bool minimized = false) =>
        new(
            Hwnd: 0x1234,
            Pid: 100,
            ProcessName: process,
            ClassName: className,
            Title: title,
            BoundsPx: new PxRect(0, 0, 1280, 720),
            ZOrder: 0,
            IsMaximized: false,
            IsMinimized: minimized,
            IsFullscreen: className == "screenClass",
            VelocityPxPerSec: PxPoint.Zero,
            TimestampSec: 1.0);

    [Fact]
    public void Classify_PowerPointSlideShowAndEditing_DistinguishesMode()
    {
        var settings = new PresenterSettings();

        AppCategory ss = AppCategoryClassifier.Classify(
            MakeWindow("powerpnt", "screenClass", "PowerPoint 슬라이드 쇼 - Deck.pptx"),
            settings,
            out PresentationModeKind ssMode);
        Assert.Equal(AppCategory.PowerPoint, ss);
        Assert.Equal(PresentationModeKind.SlideShow, ssMode);

        AppCategory edit = AppCategoryClassifier.Classify(
            MakeWindow("POWERPNT", "PPTFrameClass", "Deck.pptx - PowerPoint"),
            settings,
            out PresentationModeKind editMode);
        Assert.Equal(AppCategory.PowerPoint, edit);
        Assert.Equal(PresentationModeKind.Editing, editMode);
    }

    [Theory]
    [InlineData("code", "Chrome_WidgetWin_1", "Program.cs - desktop-battle", AppCategory.CodeEditor)]
    [InlineData("excel", "XLMAIN", "Budget.xlsx - Excel", AppCategory.Spreadsheet)]
    [InlineData("msedge", "Chrome_WidgetWin_1", "OpenAI Docs - Microsoft Edge", AppCategory.Browser)]
    [InlineData("chrome", "Chrome_WidgetWin_1", "GitHub - Google Chrome", AppCategory.Browser)]
    public void Classify_WatchedApps_MapsExpectedCategory(string proc, string cls, string title, AppCategory expected)
    {
        AppCategory actual = AppCategoryClassifier.Classify(MakeWindow(proc, cls, title), new PresenterSettings(), out _);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("msedge", "Private - [InPrivate]")]
    [InlineData("chrome", "Secret Page - Incognito")]
    [InlineData("chrome", "시크릿 탭 - Google Chrome")]
    public void Classify_IncognitoBrowser_FilteredWhenEnabled(string proc, string title)
    {
        var settings = new PresenterSettings { ExcludeIncognitoTitles = true };
        Assert.Equal(AppCategory.Unknown, AppCategoryClassifier.Classify(MakeWindow(proc, "Chrome_WidgetWin_1", title), settings, out _));

        settings.ExcludeIncognitoTitles = false;
        Assert.Equal(AppCategory.Browser, AppCategoryClassifier.Classify(MakeWindow(proc, "Chrome_WidgetWin_1", title), settings, out _));
    }

    [Fact]
    public void Classify_OwnProcessShellAndMinimized_ReturnUnknown()
    {
        var settings = new PresenterSettings();
        Assert.Equal(AppCategory.Unknown, AppCategoryClassifier.Classify(MakeWindow("desktopcompanion", "HwndWrapper", "Overlay"), settings, out _));
        Assert.Equal(AppCategory.Unknown, AppCategoryClassifier.Classify(MakeWindow("explorer", "Shell_TrayWnd", "Taskbar"), settings, out _));
        Assert.Equal(AppCategory.Unknown, AppCategoryClassifier.Classify(MakeWindow("powerpnt", "PPTFrameClass", "Deck.pptx", minimized: true), settings, out _));
    }
}
