using System.Runtime.InteropServices;
using System.Windows.Threading;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;
using WpfClipboard = System.Windows.Clipboard;

namespace DesktopCompanion.Modules.Assistant;

/// <summary>
/// Listens for WM_CLIPBOARDUPDATE on the host message window, debounces bursts (apps write several formats
/// in a row), skips content that password managers mark as private, and skips our own writes.
/// </summary>
internal sealed class ClipboardMonitor : IDisposable
{
    private const int MaxOpenAttempts = 4;

    // Formats set by password managers / clipboard-history-aware apps to keep content out of monitors.
    private static readonly string[] PrivateFormatNames =
    {
        "ExcludeClipboardContentFromMonitorProcessing",
        "Clipboard Viewer Ignore"
    };

    private readonly IOverlayHost _overlay;
    private readonly DispatcherTimer _debounce;
    private readonly Func<nint, nint, bool> _handler;
    private uint[]? _privateFormats;
    private uint _ownWriteSequence;
    private bool _listening;
    private bool _disposed;

    public ClipboardMonitor(IOverlayHost overlay, Dispatcher dispatcher)
    {
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _debounce = new DispatcherTimer(DispatcherPriority.Background, dispatcher ?? throw new ArgumentNullException(nameof(dispatcher)))
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _debounce.Tick += OnDebounceTick;
        _handler = OnClipboardUpdate;
    }

    /// <summary>Raised on the UI thread with the copied text (already filtered for private/own content).</summary>
    public event Action<string>? TextCopied;

    public void Start()
    {
        if (_listening || _disposed)
        {
            return;
        }

        _overlay.RegisterWndProcHandler(NativeConstants.WM_CLIPBOARDUPDATE, _handler);
        if (!ClipboardNative.AddClipboardFormatListener(_overlay.MessageHwnd))
        {
            Log.Warn($"AddClipboardFormatListener failed (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        _listening = true;
    }

    public void Stop()
    {
        if (!_listening)
        {
            return;
        }

        _listening = false;
        _debounce.Stop();
        ClipboardNative.RemoveClipboardFormatListener(_overlay.MessageHwnd);
        _overlay.UnregisterWndProcHandler(NativeConstants.WM_CLIPBOARDUPDATE, _handler);
    }

    /// <summary>
    /// Reads the clipboard right now (hotkey path). <paramref name="isPrivate"/> is true when a password
    /// manager flagged the content; the text is not read in that case.
    /// </summary>
    public string? ReadTextNow(out bool isPrivate)
    {
        isPrivate = IsPrivateContent();
        return isPrivate ? null : TryGetText();
    }

    /// <summary>Puts text on the clipboard and remembers the write so the listener ignores it.</summary>
    public bool WriteText(string text)
    {
        for (int attempt = 0; attempt < MaxOpenAttempts; attempt++)
        {
            try
            {
                WpfClipboard.SetText(text);
                _ownWriteSequence = ClipboardNative.GetClipboardSequenceNumber();
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(40); // another app holds the clipboard open
            }
        }

        Log.Warn("Clipboard write failed after retries.");
        return false;
    }

    private bool OnClipboardUpdate(nint wParam, nint lParam)
    {
        // Restart the debounce window on every update in a burst.
        _debounce.Stop();
        _debounce.Start();
        return false;
    }

    private void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounce.Stop();
        if (!_listening)
        {
            return;
        }

        uint sequence = ClipboardNative.GetClipboardSequenceNumber();
        if (sequence != 0 && sequence == _ownWriteSequence)
        {
            return;
        }

        if (IsPrivateContent())
        {
            return;
        }

        string? text = TryGetText();
        if (!string.IsNullOrWhiteSpace(text))
        {
            TextCopied?.Invoke(text);
        }
    }

    private bool IsPrivateContent()
    {
        _privateFormats ??= PrivateFormatNames.Select(ClipboardNative.RegisterClipboardFormat).Where(id => id != 0).ToArray();
        foreach (uint format in _privateFormats)
        {
            if (ClipboardNative.IsClipboardFormatAvailable(format))
            {
                return true;
            }
        }

        return false;
    }

    private static string? TryGetText()
    {
        for (int attempt = 0; attempt < MaxOpenAttempts; attempt++)
        {
            try
            {
                return WpfClipboard.ContainsText() ? WpfClipboard.GetText() : null;
            }
            catch (COMException)
            {
                Thread.Sleep(40);
            }
            catch (OutOfMemoryException)
            {
                return null; // very large clipboard payloads
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _debounce.Tick -= OnDebounceTick;
        _disposed = true;
    }
}
