using System.IO;
using System.Runtime.InteropServices;

namespace DesktopCompanion.Win32;

internal static class Kernel32
{
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(nint hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool QueryFullProcessImageNameW(
        nint hProcess,
        uint dwFlags,
        [Out] char[] lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentProcessId();

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    /// <summary>
    /// Anti-cheat safe process name lookup using PROCESS_QUERY_LIMITED_INFORMATION only.
    /// Returns lowercase process name without .exe extension, or empty string on denial/failure.
    /// </summary>
    public static string TryGetProcessNameLower(uint pid)
    {
        if (pid == 0)
        {
            return string.Empty;
        }

        nint handle = OpenProcess(NativeConstants.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == 0)
        {
            return string.Empty;
        }

        try
        {
            char[] buffer = new char[512];
            uint size = (uint)buffer.Length;
            if (!QueryFullProcessImageNameW(handle, 0, buffer, ref size) || size == 0)
            {
                return string.Empty;
            }

            string fullPath = new(buffer, 0, (int)size);
            string fileName = Path.GetFileNameWithoutExtension(fullPath);
            return fileName.ToLowerInvariant();
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
