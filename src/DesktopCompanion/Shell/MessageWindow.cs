using System.Windows.Interop;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Shell;

/// <summary>
/// Stable HWND_MESSAGE window hosting global RegisterHotKey bindings, clipboard format listeners,
/// WTS session notifications, and arbitrary WndProc handlers across display rebuilds.
/// </summary>
internal sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, List<Func<nint, nint, bool>>> _handlers = new();
    private bool _disposed;

    public nint Handle => _source.Handle;

    public MessageWindow()
    {
        var parameters = new HwndSourceParameters("DesktopCompanion_MessageWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            ParentWindow = NativeConstants.HWND_MESSAGE,
            WindowStyle = 0
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public void RegisterWndProcHandler(int msg, Func<nint, nint, bool> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (!_handlers.TryGetValue(msg, out List<Func<nint, nint, bool>>? list))
        {
            list = new List<Func<nint, nint, bool>>(2);
            _handlers[msg] = list;
        }

        if (!list.Contains(handler))
        {
            list.Add(handler);
        }
    }

    public void UnregisterWndProcHandler(int msg, Func<nint, nint, bool> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (_handlers.TryGetValue(msg, out List<Func<nint, nint, bool>>? list))
        {
            list.Remove(handler);
            if (list.Count == 0)
            {
                _handlers.Remove(msg);
            }
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_handlers.TryGetValue(msg, out List<Func<nint, nint, bool>>? list) && list.Count > 0)
        {
            // Snapshot count to tolerate handler removal during dispatch.
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (i >= list.Count)
                {
                    continue;
                }

                try
                {
                    if (list[i](wParam, lParam))
                    {
                        handled = true;
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"MessageWindow handler failed for msg 0x{msg:X4}", ex);
                }
            }
        }

        return 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _handlers.Clear();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
