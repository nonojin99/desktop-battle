using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TitanDesktopBattle
{
    /// <summary>
    /// Win32 API 래퍼:
    /// 1) 클릭 투과·Alt+Tab 숨김·포커스 미탈취 투명 오버레이 스타일
    /// 2) 전역 단축키 (종료/재시작/일시정지)
    /// 3) 바탕화면의 열린 창 상단 모서리 감지 (입체기동장치 와이어 앵커 포인트용, DPI 보정 포함)
    /// </summary>
    internal static class Native
    {
        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TRANSPARENT = 0x00000020; // 마우스 클릭이 아래 창으로 통과
        private const long WS_EX_TOOLWINDOW = 0x00000080;  // Alt+Tab 목록에서 숨김
        private const long WS_EX_LAYERED = 0x00080000;     // 투명 합성 창
        private const long WS_EX_NOACTIVATE = 0x08000000;  // 포커스를 뺏지 않음

        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const int DWMWA_CLOAKED = 14;

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_NOREPEAT = 0x4000;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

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

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        public static void MakeClickThroughOverlay(IntPtr hwnd)
        {
            long style = GetExStyle(hwnd);
            style |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetExStyle(hwnd, style);
        }

        /// <summary>
        /// 현재 화면에 열려 있는 일반 창들의 상단 모서리/가장자리 좌표를 오버레이 Canvas 기준 DIP 좌표로 반환합니다.
        /// DPI 스케일링(125%, 150% 등) 및 멀티 모니터 오프셋을 TransformFromDevice로 정확히 보정합니다.
        /// </summary>
        public static List<Point> GetOpenWindowAnchors(
            IntPtr ownHwnd,
            Matrix transformFromDevice,
            double overlayLeftDip,
            double overlayTopDip,
            double stageWidth,
            double stageHeight)
        {
            var anchors = new List<Point>();
            var classBuf = new StringBuilder(64);

            EnumWindows((hWnd, _) =>
            {
                if (hWnd == ownHwnd || !IsWindowVisible(hWnd) || IsIconic(hWnd))
                    return true;

                // UWP 백그라운드/가상 데스크톱에 숨겨진(Cloaked) 창 제외
                if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                // 툴팁·오버레이·바탕화면 셸 창 제외
                long ex = GetExStyle(hWnd);
                if ((ex & WS_EX_TOOLWINDOW) != 0)
                    return true;

                classBuf.Clear();
                if (GetClassName(hWnd, classBuf, classBuf.Capacity) > 0)
                {
                    string cls = classBuf.ToString();
                    if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
                        return true;
                }

                RECT rect;
                if (DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) != 0)
                {
                    if (!GetWindowRect(hWnd, out rect))
                        return true;
                }

                if (rect.Right - rect.Left < 160 || rect.Bottom - rect.Top < 120)
                    return true;

                // 물리 픽셀 → WPF DIP 변환 후, 오버레이 창 좌상단 기준 로컬 캔버스 좌표로 이동
                Point tl = transformFromDevice.Transform(new Point(rect.Left, rect.Top));
                Point tr = transformFromDevice.Transform(new Point(rect.Right, rect.Top));

                double lx = tl.X - overlayLeftDip;
                double rx = tr.X - overlayLeftDip;
                double ty = tl.Y - overlayTopDip;

                // 화면 상단~중상단(와이어를 걸기 좋은 높이)에 있는 창 상단 모서리만 채택
                if (ty >= 6 && ty <= stageHeight * 0.68)
                {
                    if (lx >= 16 && lx <= stageWidth - 16)
                        anchors.Add(new Point(lx, ty));
                    if (rx >= 16 && rx <= stageWidth - 16)
                        anchors.Add(new Point(rx, ty));
                    double mx = (lx + rx) * 0.5;
                    if (rx - lx >= 260 && mx >= 40 && mx <= stageWidth - 40)
                        anchors.Add(new Point(mx, ty));
                }

                return anchors.Count < 24;
            }, IntPtr.Zero);

            return anchors;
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
