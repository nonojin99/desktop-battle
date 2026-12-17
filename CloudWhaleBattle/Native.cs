using System;
using System.Runtime.InteropServices;

namespace CloudWhaleBattle
{
    /// <summary>Win32 호출: 클릭 통과 창 스타일과 전역 단축키.</summary>
    internal static class Native
    {
        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TRANSPARENT = 0x00000020; // 마우스 클릭이 아래 창으로 통과
        private const long WS_EX_TOOLWINDOW = 0x00000080;  // Alt+Tab 목록에서 숨김
        private const long WS_EX_LAYERED = 0x00080000;     // 투명 합성 창
        private const long WS_EX_NOACTIVATE = 0x08000000;  // 포커스를 뺏지 않음

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr value);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int value);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public static void MakeClickThroughOverlay(IntPtr hwnd)
        {
            long style = GetExStyle(hwnd);
            style |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetExStyle(hwnd, style);
        }

        private static long GetExStyle(IntPtr hwnd) =>
            IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64()
                             : GetWindowLong32(hwnd, GWL_EXSTYLE);

        private static void SetExStyle(IntPtr hwnd, long style)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(style));
            else SetWindowLong32(hwnd, GWL_EXSTYLE, unchecked((int)style));
        }
    }
}
