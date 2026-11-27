using System;
using System.Runtime.InteropServices;

namespace AltScan
{
    static class Native
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // Dark title bar (Windows 10 20H1+). Does nothing on older systems.
        public static void DarkTitleBar(IntPtr handle)
        {
            try
            {
                int on = 1;
                DwmSetWindowAttribute(handle, 20, ref on, 4);
            }
            catch (Exception) { }
        }

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);

        const int WM_GETMINMAXINFO = 0x0024;
        public static int MinW, MinH; // minimum window size in device pixels (set by MainWindow)

        // A borderless window would otherwise maximize past the screen edges and hide
        // the bottom bar under the taskbar. This limits it to the monitor work area.
        public static IntPtr MaximizeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_GETMINMAXINFO) return IntPtr.Zero;
            try
            {
                IntPtr mon = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
                if (mon != IntPtr.Zero)
                {
                    MONITORINFO mi = new MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                    if (GetMonitorInfo(mon, ref mi))
                    {
                        MINMAXINFO mm = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                        mm.ptMaxPosition.x = mi.rcWork.left - mi.rcMonitor.left;
                        mm.ptMaxPosition.y = mi.rcWork.top - mi.rcMonitor.top;
                        mm.ptMaxSize.x = mi.rcWork.right - mi.rcWork.left;
                        mm.ptMaxSize.y = mi.rcWork.bottom - mi.rcWork.top;
                        if (MinW > 0) mm.ptMinTrackSize.x = MinW;
                        if (MinH > 0) mm.ptMinTrackSize.y = MinH;
                        Marshal.StructureToPtr(mm, lParam, true);
                    }
                }
            }
            catch (Exception) { }
            handled = true;
            return IntPtr.Zero;
        }
    }
}
