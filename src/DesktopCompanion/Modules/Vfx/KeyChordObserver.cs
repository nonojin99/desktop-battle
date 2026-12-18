using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Vfx;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Modules.Vfx;

/// <summary>
/// Observe-only low-level keyboard hook (<c>WH_KEYBOARD_LL</c>) running on a dedicated Win32
/// message-loop thread (<c>DesktopCompanion.KeyHook</c>).
/// <list type="bullet">
///   <item>STRICTLY observe-only: always returns <c>CallNextHookEx</c> immediately (&lt; 0.1 ms), never swallows keys.</item>
///   <item>IME-safe: never calls <c>ToUnicode</c>/<c>ToAscii</c>/<c>GetKeyboardState</c>; skips IME, Escape, injected, and unmodified typing keys inside the callback.</item>
///   <item>Anti-cheat &amp; fullscreen safe: completely unhooks (<c>UnhookWindowsHookEx</c>) whenever paused, disabled, or <see cref="SuppressionState.Dormant"/>.</item>
/// </list>
/// </summary>
internal sealed class KeyChordObserver : IDisposable
{
    private const uint WmSetHookActive = 0x0402; // WM_USER + 2
    private const int MaxQueuedSamples = 64;

    private readonly IUiDispatcher _ui;
    private readonly Func<double> _clockSec;
    private readonly ConcurrentQueue<KeyPressSample> _queue = new();
    private readonly ManualResetEventSlim _threadReady = new(false);
    private readonly object _lifecycleLock = new();

    // Kept rooted for the full lifetime of the observer so GC can never collect the unmanaged callback delegate.
    private readonly LowLevelKeyboardProc _pinnedHookProc;

    private Thread? _thread;
    private uint _nativeThreadId;
    private nint _hookHandle;
    private int _queuedCount;
    private int _drainScheduled;
    private volatile bool _desiredActive;
    private volatile bool _ignoreInjectedKeys = true;
    private volatile bool _disposed;

    public event Action<KeyPressSample>? KeySampled;

    public bool IsHookInstalled => Volatile.Read(ref _hookHandle) != 0;

    public bool IgnoreInjectedKeys
    {
        get => _ignoreInjectedKeys;
        set => _ignoreInjectedKeys = value;
    }

    public KeyChordObserver(IUiDispatcher ui, Func<double> clockSec, bool ignoreInjectedKeys = true)
    {
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _clockSec = clockSec ?? throw new ArgumentNullException(nameof(clockSec));
        _ignoreInjectedKeys = ignoreInjectedKeys;
        _pinnedHookProc = HookCallback;
    }

    /// <summary>
    /// Installs or completely uninstalls the <c>WH_KEYBOARD_LL</c> hook on the dedicated hook thread.
    /// </summary>
    public void SetActive(bool enabled)
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _desiredActive = enabled;

            if (enabled)
            {
                EnsureThreadStartedLocked();
            }

            uint tid = Volatile.Read(ref _nativeThreadId);
            if (tid != 0)
            {
                User32.PostThreadMessageW(tid, WmSetHookActive, enabled ? (nuint)1 : 0, 0);
            }
        }
    }

    private void EnsureThreadStartedLocked()
    {
        if (_thread is not null)
        {
            return;
        }

        _threadReady.Reset();
        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "DesktopCompanion.KeyHook"
        };
        _thread.Start();
        _threadReady.Wait(TimeSpan.FromSeconds(2));
    }

    private void ThreadMain()
    {
        try
        {
            uint tid = Kernel32.GetCurrentThreadId();
            Volatile.Write(ref _nativeThreadId, tid);

            // Per MSDN PostThreadMessageW Remarks, force Win32 thread message queue creation via
            // PeekMessageW BEFORE signaling _threadReady so PostThreadMessageW never fails with 1444.
            User32.PeekMessageW(out _, 0, User32.WM_USER, User32.WM_USER, User32.PM_NOREMOVE);
            _threadReady.Set();

            if (_disposed)
            {
                return;
            }

            // Apply initial desired hook state directly on this thread before pumping messages.
            ApplyHookStateOnHookThread(_desiredActive && !_disposed);

            while (!_disposed && User32.GetMessageW(out MSG msg, 0, 0, 0) > 0)
            {
                if (msg.hwnd == 0 && msg.message == WmSetHookActive)
                {
                    bool shouldHook = msg.wParam != 0 && _desiredActive && !_disposed;
                    ApplyHookStateOnHookThread(shouldHook);
                    continue;
                }

                User32.TranslateMessage(ref msg);
                User32.DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"KeyChordObserver thread exited with error: {ex.Message}");
        }
        finally
        {
            ApplyHookStateOnHookThread(false);
            Volatile.Write(ref _nativeThreadId, 0);
            GC.KeepAlive(_pinnedHookProc);
        }
    }

    private void ApplyHookStateOnHookThread(bool enable)
    {
        if (enable)
        {
            if (_hookHandle != 0)
            {
                return;
            }

            // GetModuleHandleW(null) is safe under .NET 8 single-file publishing and avoids ERROR_HOOK_NEEDS_HMOD.
            nint hMod = Kernel32.GetModuleHandleW(null);
            nint handle = User32.SetWindowsHookExW(User32.WH_KEYBOARD_LL, _pinnedHookProc, hMod, 0);
            if (handle == 0 && hMod != 0)
            {
                handle = User32.SetWindowsHookExW(User32.WH_KEYBOARD_LL, _pinnedHookProc, 0, 0);
            }

            if (handle == 0)
            {
                int err = Marshal.GetLastWin32Error();
                Log.Warn($"KeyChordObserver failed to install WH_KEYBOARD_LL (Win32 error {err}).");
            }
            else
            {
                Volatile.Write(ref _hookHandle, handle);
            }
        }
        else
        {
            nint existing = Interlocked.Exchange(ref _hookHandle, 0);
            if (existing != 0)
            {
                User32.UnhookWindowsHookEx(existing);
            }

            ClearQueue();
        }
    }

    private unsafe nint HookCallback(int nCode, nuint wParam, nint lParam)
    {
        if (nCode == 0 &&
            (wParam == User32.WM_KEYDOWN || wParam == User32.WM_SYSKEYDOWN) &&
            lParam != 0 &&
            _desiredActive &&
            !_disposed)
        {
            KBDLLHOOKSTRUCT kb = *(KBDLLHOOKSTRUCT*)lParam;
            bool isInjected = (kb.flags & (User32.LLKHF_INJECTED | User32.LLKHF_LOWER_IL_INJECTED)) != 0;

            if (!(_ignoreInjectedKeys && isInjected))
            {
                int vk = unchecked((int)kb.vkCode);

                // Strictly skip Escape (0x1B), modifier-only keys, and IME composition keys immediately.
                if (!VirtualKeys.IsEscape(vk) && !VirtualKeys.IsIgnoredOrModifierOnly(vk))
                {
                    bool ctrl = (User32.GetAsyncKeyState(User32.VK_CONTROL) & 0x8000) != 0;
                    bool alt = (User32.GetAsyncKeyState(User32.VK_MENU) & 0x8000) != 0;

                    // Only forward modified chords (Ctrl/Alt) so regular typing never wakes the UI thread.
                    if (ctrl || alt)
                    {
                        bool shift = (User32.GetAsyncKeyState(User32.VK_SHIFT) & 0x8000) != 0;
                        EnqueueSample(new KeyPressSample(vk, ctrl, alt, shift, _clockSec(), isInjected));
                    }
                }
            }
        }

        // STRICT observe-only invariant: always forward immediately to the next hook.
        return User32.CallNextHookEx(0, nCode, wParam, lParam);
    }

    private void EnqueueSample(KeyPressSample sample)
    {
        while (Volatile.Read(ref _queuedCount) >= MaxQueuedSamples && _queue.TryDequeue(out _))
        {
            Interlocked.Decrement(ref _queuedCount);
        }

        _queue.Enqueue(sample);
        Interlocked.Increment(ref _queuedCount);

        if (Interlocked.Exchange(ref _drainScheduled, 1) == 0)
        {
            _ui.Post(DrainSamplesOnUiThread);
        }
    }

    private void DrainSamplesOnUiThread()
    {
        Interlocked.Exchange(ref _drainScheduled, 0);

        if (_disposed || !_desiredActive)
        {
            ClearQueue();
            return;
        }

        Action<KeyPressSample>? handler = KeySampled;
        while (_queue.TryDequeue(out KeyPressSample sample))
        {
            Interlocked.Decrement(ref _queuedCount);
            handler?.Invoke(sample);
        }
    }

    private void ClearQueue()
    {
        while (_queue.TryDequeue(out _))
        {
            Interlocked.Decrement(ref _queuedCount);
        }
    }

    public void Dispose()
    {
        Thread? threadToJoin;
        uint tid;

        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _desiredActive = false;
            threadToJoin = _thread;
            _thread = null;
            tid = Volatile.Read(ref _nativeThreadId);
        }

        if (tid != 0)
        {
            User32.PostThreadMessageW(tid, NativeConstants.WM_QUIT, 0, 0);
        }

        if (threadToJoin is not null && threadToJoin.IsAlive && Thread.CurrentThread != threadToJoin)
        {
            threadToJoin.Join(TimeSpan.FromSeconds(1));
        }

        ClearQueue();
        _threadReady.Dispose();
    }
}
