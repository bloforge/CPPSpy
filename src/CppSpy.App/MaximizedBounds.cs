using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace CppSpy.App;

internal static class MaximizedBounds
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 2;
    private const uint AbmGetState = 4;
    private const uint AbmGetTaskbarPos = 5;
    private const int AbsAutoHide = 1;
    private const uint EdgeLeft = 0, EdgeTop = 1, EdgeRight = 2;

    public static void Attach(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(handle)?.AddHook((IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (message == WmGetMinMaxInfo) handled = Apply(window, hwnd, lParam);
            return IntPtr.Zero;
        });
    }

    private static bool Apply(Window window, IntPtr hwnd, IntPtr lParam)
    {
        IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref monitorInfo)) return false;

        var work = monitorInfo.Work;
        if (TaskbarAutoHideEdge() is { } edge)
        {
            if (edge == EdgeLeft) work.Left++;
            else if (edge == EdgeTop) work.Top++;
            else if (edge == EdgeRight) work.Right--;
            else work.Bottom--;
        }

        var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        info.MaxPosition = new Point32 { X = work.Left - monitorInfo.Monitor.Left, Y = work.Top - monitorInfo.Monitor.Top };
        info.MaxSize = new Point32 { X = work.Right - work.Left, Y = work.Bottom - work.Top };
        var dpi = VisualTreeHelper.GetDpi(window);
        info.MinTrackSize = new Point32
        {
            X = Math.Max(info.MinTrackSize.X, (int)Math.Ceiling(window.MinWidth * dpi.DpiScaleX)),
            Y = Math.Max(info.MinTrackSize.Y, (int)Math.Ceiling(window.MinHeight * dpi.DpiScaleY)),
        };
        Marshal.StructureToPtr(info, lParam, false);
        return true;
    }

    private static uint? TaskbarAutoHideEdge()
    {
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        if (((uint)SHAppBarMessage(AbmGetState, ref data) & AbsAutoHide) == 0) return null;
        return SHAppBarMessage(AbmGetTaskbarPos, ref data) == UIntPtr.Zero ? null : data.Edge;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point32 Reserved;
        public Point32 MaxSize;
        public Point32 MaxPosition;
        public Point32 MinTrackSize;
        public Point32 MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect32 Monitor;
        public Rect32 Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public IntPtr Window;
        public uint CallbackMessage;
        public uint Edge;
        public Rect32 Rect;
        public IntPtr Param;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
}
