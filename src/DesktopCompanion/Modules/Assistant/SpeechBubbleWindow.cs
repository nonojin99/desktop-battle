using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DesktopCompanion.Core.Assistant;
using DesktopCompanion.Win32;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfSize = System.Windows.Size;
using WpfTextBox = System.Windows.Controls.TextBox;
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace DesktopCompanion.Modules.Assistant;

/// <summary>
/// Clickable, non-activating speech bubble rendered from an <see cref="AssistantBubbleView"/>.
/// Clicking its buttons never steals keyboard focus from the app the user is typing in (WM_MOUSEACTIVATE →
/// MA_NOACTIVATE, WS_EX_NOACTIVATE via <c>OverlayHost.ApplyInteractiveWindowPolicy</c>). Positioned in
/// physical pixels with SetWindowPos, like <c>CharacterWindow</c>.
/// </summary>
internal sealed class SpeechBubbleWindow : Window
{
    public const double BubbleWidthDip = 320.0;
    public const double TailHeightDip = 10.0;
    private const double TailHalfWidthDip = 9.0;
    private const double BodyMaxHeightDip = 220.0;

    private static readonly SolidColorBrush PanelBrush = Freeze(new SolidColorBrush(WpfColor.FromArgb(0xF2, 28, 31, 38)));
    private static readonly SolidColorBrush BorderBrushColor = Freeze(new SolidColorBrush(WpfColor.FromRgb(255, 196, 64)));
    private static readonly SolidColorBrush TitleBrush = Freeze(new SolidColorBrush(WpfColor.FromRgb(255, 214, 120)));
    private static readonly SolidColorBrush BodyBrush = Freeze(new SolidColorBrush(WpfColor.FromRgb(232, 236, 244)));
    private static readonly SolidColorBrush PrimaryBrush = Freeze(new SolidColorBrush(WpfColor.FromRgb(58, 120, 216)));
    private static readonly SolidColorBrush SecondaryBrush = Freeze(new SolidColorBrush(WpfColor.FromRgb(52, 58, 72)));

    private readonly Grid _root;
    private readonly Border _panel;
    private readonly Polygon _tailFill;
    private readonly Polyline _tailEdge;
    private readonly TextBlock _title;
    private readonly WpfTextBox _body;
    private readonly ProgressBar _progress;
    private readonly WrapPanel _buttons;
    private readonly DispatcherTimer _copiedFlash;

    private nint _hwnd;
    private WpfButton? _flashingButton;
    private object? _flashingOriginalContent;

    public SpeechBubbleWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        Top = -32000;
        Width = BubbleWidthDip;
        Height = 120;
        Title = "DesktopCompanion Assistant";

        _title = new TextBlock
        {
            Foreground = TitleBrush,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };

        var close = new WpfButton
        {
            Content = "✕",
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0),
            Background = WpfBrushes.Transparent,
            Foreground = BodyBrush,
            BorderThickness = new Thickness(0),
            Cursor = WpfCursors.Hand,
            ToolTip = "닫기 (Ctrl+Alt+X)"
        };
        close.Click += (_, _) => ButtonPressed?.Invoke(AssistantButtonIds.Dismiss);

        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(_title);

        _body = new WpfTextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Background = WpfBrushes.Transparent,
            Foreground = BodyBrush,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            FontSize = 13,
            MaxHeight = BodyMaxHeightDip,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Cursor = WpfCursors.IBeam
        };

        _progress = new ProgressBar
        {
            Height = 3,
            IsIndeterminate = true,
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = BorderBrushColor,
            Background = SecondaryBrush,
            BorderThickness = new Thickness(0),
            Visibility = Visibility.Collapsed
        };

        _buttons = new WrapPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };

        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(_body);
        stack.Children.Add(_progress);
        stack.Children.Add(_buttons);

        _panel = new Border
        {
            Background = PanelBrush,
            BorderBrush = BorderBrushColor,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 9, 10, 10),
            Child = stack
        };

        // The fill reaches 3 DIP into the panel to hide the border segment under the tail;
        // the edge polyline strokes only the two slanted sides.
        _tailFill = new Polygon { Fill = PanelBrush, HorizontalAlignment = WpfHorizontalAlignment.Left };
        _tailEdge = new Polyline
        {
            Stroke = BorderBrushColor,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = WpfHorizontalAlignment.Left
        };

        _root = new Grid { Width = BubbleWidthDip };
        _root.Children.Add(_panel);
        _root.Children.Add(_tailFill);
        _root.Children.Add(_tailEdge);
        Content = _root;
        SetTail(BubbleTailSide.Bottom, BubbleWidthDip * 0.5);

        _copiedFlash = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
        _copiedFlash.Tick += (_, _) => EndCopiedFlash();

        SourceInitialized += OnSourceInitialized;
        MouseEnter += (_, _) => HoverChanged?.Invoke(true);
        MouseLeave += (_, _) => HoverChanged?.Invoke(false);
        DpiChanged += (_, _) => LayoutInvalidated?.Invoke();
    }

    public event Action<string>? ButtonPressed;

    public event Action<bool>? HoverChanged;

    /// <summary>Raised when the bubble needs to be re-measured / re-placed (e.g. it moved to a monitor with another DPI).</summary>
    public event Action? LayoutInvalidated;

    public long RenderedVersion { get; private set; } = -1;

    public void Render(AssistantBubbleView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        EndCopiedFlash();
        RenderedVersion = view.Version;

        _title.Text = view.Title;
        _body.Text = view.Body;
        _body.ScrollToHome();
        _body.Visibility = string.IsNullOrEmpty(view.Body) ? Visibility.Collapsed : Visibility.Visible;
        _progress.Visibility = view.Phase == AssistantBubblePhase.Thinking ? Visibility.Visible : Visibility.Collapsed;

        _buttons.Children.Clear();
        foreach (BubbleButton spec in view.Buttons)
        {
            var button = new WpfButton
            {
                Content = spec.Label,
                Tag = spec.Id,
                MinWidth = 64,
                Height = 26,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 4),
                Background = spec.IsPrimary ? PrimaryBrush : SecondaryBrush,
                Foreground = WpfBrushes.White,
                BorderThickness = new Thickness(0),
                Cursor = WpfCursors.Hand,
                FontSize = 12.5
            };
            button.Click += OnActionButtonClick;
            _buttons.Children.Add(button);
        }

        _buttons.Visibility = view.Buttons.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Content height (panel + tail) in DIPs at <see cref="BubbleWidthDip"/>.</summary>
    public double MeasureHeightDip()
    {
        // The panel's margin already reserves TailHeightDip on the tail side, so DesiredSize includes the tail.
        _panel.Measure(new WpfSize(BubbleWidthDip, double.PositiveInfinity));
        return Math.Ceiling(_panel.DesiredSize.Height);
    }

    /// <summary>Moves / resizes the window to <paramref name="placement"/> (physical pixels) and points the tail.</summary>
    public void ApplyPlacement(BubblePlacement placement, double dpiScale)
    {
        double scale = Math.Max(0.5, dpiScale);
        SetTail(placement.TailSide, placement.TailOffsetPx / scale);

        double heightDip = placement.BoundsPx.Height / scale;
        Height = heightDip;
        _root.Height = heightDip;

        if (_hwnd == 0)
        {
            return;
        }

        User32.SetWindowPos(
            _hwnd,
            NativeConstants.HWND_TOPMOST,
            (int)Math.Round(placement.BoundsPx.Left),
            (int)Math.Round(placement.BoundsPx.Top),
            (int)Math.Round(placement.BoundsPx.Width),
            (int)Math.Round(placement.BoundsPx.Height),
            NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOOWNERZORDER);
    }

    /// <summary>Briefly relabels the pressed copy button so the user sees the copy happened.</summary>
    public void FlashCopied()
    {
        WpfButton? copy = _buttons.Children.OfType<WpfButton>().FirstOrDefault(b => Equals(b.Tag, AssistantButtonIds.CopyAnswer));
        if (copy is null)
        {
            return;
        }

        EndCopiedFlash();
        _flashingButton = copy;
        _flashingOriginalContent = copy.Content;
        copy.Content = "복사됨 ✓";
        _copiedFlash.Start();
    }

    private void EndCopiedFlash()
    {
        _copiedFlash.Stop();
        if (_flashingButton is not null)
        {
            _flashingButton.Content = _flashingOriginalContent;
            _flashingButton = null;
            _flashingOriginalContent = null;
        }
    }

    private void OnActionButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is WpfButton { Tag: string id })
        {
            ButtonPressed?.Invoke(id);
        }
    }

    private void SetTail(BubbleTailSide side, double tailXDip)
    {
        double x = Math.Clamp(tailXDip, TailHalfWidthDip + 10, BubbleWidthDip - TailHalfWidthDip - 10);
        double l = x - TailHalfWidthDip;
        double r = x + TailHalfWidthDip;
        const double overlap = 3.0;

        if (side == BubbleTailSide.Bottom)
        {
            // Panel on top, tail hangs below it pointing down. Tail shapes are bottom-aligned, height = TailHeightDip.
            _panel.Margin = new Thickness(0, 0, 0, TailHeightDip);
            _tailFill.VerticalAlignment = VerticalAlignment.Bottom;
            _tailEdge.VerticalAlignment = VerticalAlignment.Bottom;
            _tailFill.Points = new PointCollection { new(l, -overlap), new(x, TailHeightDip), new(r, -overlap) };
            _tailEdge.Points = new PointCollection { new(l, 0), new(x, TailHeightDip), new(r, 0) };
        }
        else
        {
            // Panel below, tail above it pointing up. Shapes are top-aligned.
            _panel.Margin = new Thickness(0, TailHeightDip, 0, 0);
            _tailFill.VerticalAlignment = VerticalAlignment.Top;
            _tailEdge.VerticalAlignment = VerticalAlignment.Top;
            _tailFill.Points = new PointCollection { new(l, TailHeightDip + overlap), new(x, 0), new(r, TailHeightDip + overlap) };
            _tailEdge.Points = new PointCollection { new(l, TailHeightDip), new(x, 0), new(r, TailHeightDip) };
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    private static nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeConstants.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new nint(NativeConstants.MA_NOACTIVATE);
        }

        return 0;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
