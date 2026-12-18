using System.Collections.Concurrent;

namespace DesktopCompanion.Win32;

internal readonly record struct WinEventRecord(uint EventType, nint Hwnd, uint EventTimeMs);

/// <summary>
/// Dedicated Win32 message-loop thread hosting out-of-context SetWinEventHook subscriptions.
/// Never blocks the UI thread; records top-level window events asynchronously into a bounded queue
/// and coalesces wake signals. Supports unhooking EVENT_OBJECT_LOCATIONCHANGE during Dormant state.
/// </summary>
internal sealed class WinEventHookThread : IDisposable
{
    private const uint WmToggleLocationHook = 0x0401; // WM_USER + 1
    private const int MaxQueuedEvents = 512;

    private readonly ConcurrentQueue<WinEventRecord> _queue = new();
    private readonly ManualResetEventSlim _started = new(false);
    private readonly WinEventDelegate _pinnedCallback;

    private Thread? _thread;
    private uint _nativeThreadId;
    private volatile bool _disposed;
    private volatile bool _locationHookDesired = true;
    private int _foregroundDirty;
    private int _anyEventDirty;
    private int _queuedCount;

    private nint _hookForeground;
    private nint _hookMoveSizeEnd;
    private nint _hookMinimize;
    private nint _hookDestroy;
    private nint _hookLocation;
    private nint _hookNameChange;

    public event Action? ForegroundSignal;

    public WinEventHookThread()
    {
        _pinnedCallback = OnWinEvent;
    }

    public bool HasPendingEvents => Volatile.Read(ref _anyEventDirty) != 0 || !_queue.IsEmpty;

    public void Start()
    {
        if (_disposed || _thread is not null)
        {
            return;
        }

        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "DesktopCompanion.WinEventHookThread"
        };
        _thread.Start();
        _started.Wait(TimeSpan.FromSeconds(2));
    }

    public void SetLocationChangeHookEnabled(bool enabled)
    {
        _locationHookDesired = enabled;
        uint tid = Volatile.Read(ref _nativeThreadId);
        if (tid != 0 && !_disposed)
        {
            User32.PostThreadMessageW(tid, WmToggleLocationHook, enabled ? (nuint)1 : 0, 0);
        }
    }

    public int DrainEvents(List<WinEventRecord> destination)
    {
        destination.Clear();
        Interlocked.Exchange(ref _anyEventDirty, 0);
        Interlocked.Exchange(ref _foregroundDirty, 0);

        int count = 0;
        while (_queue.TryDequeue(out WinEventRecord rec))
        {
            Interlocked.Decrement(ref _queuedCount);
            destination.Add(rec);
            count++;
        }

        return count;
    }

    private void ThreadMain()
    {
        uint tid = Kernel32.GetCurrentThreadId();
        Volatile.Write(ref _nativeThreadId, tid);

        uint flags = NativeConstants.WINEVENT_OUTOFCONTEXT | NativeConstants.WINEVENT_SKIPOWNPROCESS;
        _hookForeground = User32.SetWinEventHook(
            NativeConstants.EVENT_SYSTEM_FOREGROUND,
            NativeConstants.EVENT_SYSTEM_FOREGROUND,
            0, _pinnedCallback, 0, 0, flags);

        _hookMoveSizeEnd = User32.SetWinEventHook(
            NativeConstants.EVENT_SYSTEM_MOVESIZEEND,
            NativeConstants.EVENT_SYSTEM_MOVESIZEEND,
            0, _pinnedCallback, 0, 0, flags);

        _hookMinimize = User32.SetWinEventHook(
            NativeConstants.EVENT_SYSTEM_MINIMIZESTART,
            NativeConstants.EVENT_SYSTEM_MINIMIZEEND,
            0, _pinnedCallback, 0, 0, flags);

        _hookDestroy = User32.SetWinEventHook(
            NativeConstants.EVENT_OBJECT_DESTROY,
            NativeConstants.EVENT_OBJECT_DESTROY,
            0, _pinnedCallback, 0, 0, flags);

        if (_locationHookDesired)
        {
            _hookLocation = User32.SetWinEventHook(
                NativeConstants.EVENT_OBJECT_LOCATIONCHANGE,
                NativeConstants.EVENT_OBJECT_LOCATIONCHANGE,
                0, _pinnedCallback, 0, 0, flags);
        }

        _hookNameChange = User32.SetWinEventHook(
            NativeConstants.EVENT_OBJECT_NAMECHANGE,
            NativeConstants.EVENT_OBJECT_NAMECHANGE,
            0, _pinnedCallback, 0, 0, flags);

        _started.Set();

        while (User32.GetMessageW(out MSG msg, 0, 0, 0) > 0)
        {
            if (msg.hwnd == 0 && msg.message == WmToggleLocationHook)
            {
                bool enable = msg.wParam != 0;
                if (enable && _hookLocation == 0)
                {
                    _hookLocation = User32.SetWinEventHook(
                        NativeConstants.EVENT_OBJECT_LOCATIONCHANGE,
                        NativeConstants.EVENT_OBJECT_LOCATIONCHANGE,
                        0, _pinnedCallback, 0, 0, flags);
                }
                else if (!enable && _hookLocation != 0)
                {
                    User32.UnhookWinEvent(_hookLocation);
                    _hookLocation = 0;
                }

                continue;
            }

            User32.TranslateMessage(ref msg);
            User32.DispatchMessageW(ref msg);
        }

        UnhookAll();
    }

    private void OnWinEvent(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (hwnd == 0 || idObject != NativeConstants.OBJID_WINDOW || idChild != 0)
        {
            return;
        }

        // Prevent unbounded backlog during aggressive move/resize storms.
        while (Volatile.Read(ref _queuedCount) >= MaxQueuedEvents && _queue.TryDequeue(out _))
        {
            Interlocked.Decrement(ref _queuedCount);
        }

        _queue.Enqueue(new WinEventRecord(eventType, hwnd, dwmsEventTime));
        Interlocked.Increment(ref _queuedCount);
        Interlocked.Exchange(ref _anyEventDirty, 1);

        if (eventType == NativeConstants.EVENT_SYSTEM_FOREGROUND &&
            Interlocked.Exchange(ref _foregroundDirty, 1) == 0)
        {
            ForegroundSignal?.Invoke();
        }
    }

    private void UnhookAll()
    {
        Unhook(ref _hookForeground);
        Unhook(ref _hookMoveSizeEnd);
        Unhook(ref _hookMinimize);
        Unhook(ref _hookDestroy);
        Unhook(ref _hookLocation);
        Unhook(ref _hookNameChange);
    }

    private static void Unhook(ref nint handle)
    {
        if (handle != 0)
        {
            User32.UnhookWinEvent(handle);
            handle = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        uint tid = Volatile.Read(ref _nativeThreadId);
        if (tid != 0)
        {
            User32.PostThreadMessageW(tid, NativeConstants.WM_QUIT, 0, 0);
        }

        if (_thread is not null && _thread.IsAlive && Thread.CurrentThread != _thread)
        {
            _thread.Join(TimeSpan.FromSeconds(1));
        }

        _started.Dispose();
    }
}
