using System.Runtime.InteropServices;

namespace DesktopCompanion.Win32;

internal static class Dwmapi
{
    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(
        nint hwnd,
        int dwAttribute,
        out int pvAttribute,
        int cbAttribute);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(
        nint hwnd,
        int dwAttribute,
        out RECT pvAttribute,
        int cbAttribute);

    public static bool IsWindowCloaked(nint hwnd)
    {
        int hr = DwmGetWindowAttribute(hwnd, NativeConstants.DWMWA_CLOAKED, out int cloaked, sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    public static bool TryGetExtendedFrameBounds(nint hwnd, out RECT rect)
    {
        int hr = DwmGetWindowAttribute(hwnd, NativeConstants.DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>());
        return hr == 0 && rect.Right > rect.Left && rect.Bottom > rect.Top;
    }

    public static bool TryGetCaptionButtonBounds(nint hwnd, out RECT rect)
    {
        int hr = DwmGetWindowAttribute(hwnd, NativeConstants.DWMWA_CAPTION_BUTTON_BOUNDS, out rect, Marshal.SizeOf<RECT>());
        return hr == 0 && rect.Right > rect.Left && rect.Bottom > rect.Top;
    }
}
