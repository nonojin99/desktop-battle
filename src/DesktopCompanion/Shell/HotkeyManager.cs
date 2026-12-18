using System.Runtime.InteropServices;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Win32;
using Forms = System.Windows.Forms;

namespace DesktopCompanion.Shell;

/// <summary>
/// Manages global Win32 hotkeys hosted on the stable HWND_MESSAGE window.
/// Parses gesture strings such as "Ctrl+Alt+Q" or "Ctrl+Alt+1".
/// </summary>
internal sealed class HotkeyManager : IHotkeyManager, IDisposable
{
    private readonly MessageWindow _messageWindow;
    private readonly Dictionary<string, (int AtomId, Action Callback)> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Action> _byAtomId = new();
    private int _nextId = 100;
    private bool _disposed;

    public event Action<string, string>? RegistrationConflict;

    public HotkeyManager(MessageWindow messageWindow)
    {
        _messageWindow = messageWindow ?? throw new ArgumentNullException(nameof(messageWindow));
        _messageWindow.RegisterWndProcHandler(NativeConstants.WM_HOTKEY, OnWmHotKey);
    }

    public bool Register(string id, string gesture, Action callback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(callback);

        Unregister(id);

        if (!TryParseGesture(gesture, out uint modifiers, out uint vk))
        {
            Log.Warn($"Hotkey '{id}' has invalid gesture '{gesture}'.");
            return false;
        }

        int atomId = ++_nextId;
        bool ok = User32.RegisterHotKey(_messageWindow.Handle, atomId, modifiers | NativeConstants.MOD_NOREPEAT, vk);
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            Log.Warn($"Failed to register hotkey '{id}' ({gesture}), Win32 error {err}.");
            RegistrationConflict?.Invoke(id, gesture);
            return false;
        }

        _byName[id] = (atomId, callback);
        _byAtomId[atomId] = callback;
        return true;
    }

    public void Unregister(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        if (_byName.TryGetValue(id, out (int AtomId, Action Callback) entry))
        {
            User32.UnregisterHotKey(_messageWindow.Handle, entry.AtomId);
            _byName.Remove(id);
            _byAtomId.Remove(entry.AtomId);
        }
    }

    public static bool TryParseGesture(string? gesture, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;

        if (string.IsNullOrWhiteSpace(gesture))
        {
            return false;
        }

        string[] parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            string token = parts[i];
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeConstants.MOD_CONTROL;
                continue;
            }

            if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeConstants.MOD_ALT;
                continue;
            }

            if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeConstants.MOD_SHIFT;
                continue;
            }

            if (token.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeConstants.MOD_WIN;
                continue;
            }

            if (TryParseKey(token, out uint parsedVk))
            {
                vk = parsedVk;
            }
            else
            {
                return false;
            }
        }

        return vk != 0;
    }

    private static bool TryParseKey(string token, out uint vk)
    {
        vk = 0;
        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
            {
                vk = c;
                return true;
            }

            if (c is >= '0' and <= '9')
            {
                vk = c;
                return true;
            }
        }

        if (Enum.TryParse(token, ignoreCase: true, out Forms.Keys formsKey))
        {
            vk = (uint)(formsKey & Forms.Keys.KeyCode);
            return vk != 0;
        }

        return false;
    }

    private bool OnWmHotKey(nint wParam, nint lParam)
    {
        int atomId = unchecked((int)wParam.ToInt64());
        if (_byAtomId.TryGetValue(atomId, out Action? cb))
        {
            cb();
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _messageWindow.UnregisterWndProcHandler(NativeConstants.WM_HOTKEY, OnWmHotKey);

        foreach ((int atomId, _) in _byName.Values)
        {
            User32.UnregisterHotKey(_messageWindow.Handle, atomId);
        }

        _byName.Clear();
        _byAtomId.Clear();
    }
}
