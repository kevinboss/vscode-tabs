using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VsCodeTabs;

internal readonly record struct FrameMargins(int Left, int Top, int Right, int Bottom);

internal static class Win
{
    static readonly Dictionary<uint, (SafeProcessHandle Handle, string? Path)> processPaths = [];
    static readonly Dictionary<IntPtr, FrameMargins> margins = [];
    static FrameMargins lastMargins;

    public static bool IsVsCodeMain(IntPtr hwnd, bool includeStashed = false) =>
        IsVsCodeFrame(hwnd) && (includeStashed || !IsStashed(hwnd)) && !IsCloaked(hwnd);

    public static bool IsVsCodeFrame(IntPtr hwnd)
    {
        if (!Native.IsWindow(hwnd) || ClassName(hwnd) != "Chrome_WidgetWin_1")
            return false;
        if (Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero)
            return false;
        var style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
        if ((style & Native.WS_THICKFRAME) == 0)
            return false;
        return string.Equals(
            Path.GetFileName(ProcessPath(hwnd)),
            "Code.exe",
            StringComparison.OrdinalIgnoreCase
        );
    }

    public static bool IsStashed(IntPtr hwnd) =>
        (Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() & Native.WS_EX_TOOLWINDOW)
        != 0;

    public static void SetToolWindow(IntPtr hwnd, bool value)
    {
        var exStyle = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        exStyle = value
            ? exStyle | Native.WS_EX_TOOLWINDOW
            : exStyle & ~(long)Native.WS_EX_TOOLWINDOW;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    public static void RepairMaximizedFrame(IntPtr hwnd)
    {
        if (!Native.IsZoomed(hwnd))
            return;
        Native.GetWindowRect(hwnd, out var outer);
        var client = Point.Empty;
        Native.ClientToScreen(hwnd, ref client);
        if (client.X != outer.Left || client.Y != outer.Top)
            return;
        Native.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            Native.SWP_NOMOVE
                | Native.SWP_NOSIZE
                | Native.SWP_NOZORDER
                | Native.SWP_NOACTIVATE
                | Native.SWP_FRAMECHANGED
        );
    }

    public static Rectangle OuterBounds(IntPtr hwnd)
    {
        Native.GetWindowRect(hwnd, out var rect);
        return rect.ToRectangle();
    }

    public static string? ProcessPath(IntPtr hwnd)
    {
        _ = Native.GetWindowThreadProcessId(hwnd, out var processId);
        if (processPaths.TryGetValue(processId, out var known))
        {
            if (Native.WaitForSingleObject(known.Handle, 0) != Native.WAIT_OBJECT_0)
                return known.Path;
            known.Handle.Dispose();
            processPaths.Remove(processId);
        }
        var handle = Native.OpenProcess(
            Native.PROCESS_QUERY_LIMITED_INFORMATION | Native.SYNCHRONIZE,
            false,
            processId
        );
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }
        var path = ImagePath(handle);
        processPaths[processId] = (handle, path);
        return path;
    }

    public static void ForgetExitedProcesses()
    {
        foreach (
            var (processId, known) in processPaths
                .Where(entry =>
                    Native.WaitForSingleObject(entry.Value.Handle, 0) == Native.WAIT_OBJECT_0
                )
                .ToList()
        )
        {
            known.Handle.Dispose();
            processPaths.Remove(processId);
        }
    }

    public static string? ProcessPathOf(uint processId)
    {
        using var handle = Native.OpenProcess(
            Native.PROCESS_QUERY_LIMITED_INFORMATION,
            false,
            processId
        );
        return handle.IsInvalid ? null : ImagePath(handle);
    }

    static string? ImagePath(SafeProcessHandle handle)
    {
        var size = 1024;
        var buffer = new char[size];
        return Native.QueryFullProcessImageName(handle, 0, buffer, ref size)
            ? new string(buffer, 0, size)
            : null;
    }

    public static string Title(IntPtr hwnd)
    {
        var buffer = new char[Native.GetWindowTextLength(hwnd) + 1];
        var length = Native.GetWindowText(hwnd, buffer, buffer.Length);
        return new string(buffer, 0, length);
    }

    public static bool IsCloaked(IntPtr hwnd) =>
        Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0
        && cloaked != 0;

    public static int TopBorder(IntPtr hwnd) =>
        Native.IsZoomed(hwnd) ? 0
        : Native.DwmGetWindowAttribute(
            hwnd,
            Native.DWMWA_VISIBLE_FRAME_BORDER_THICKNESS,
            out int thickness,
            sizeof(int)
        ) == 0
            ? thickness
        : 1;

    public static float Scale(IntPtr hwnd)
    {
        var dpi = Native.GetDpiForWindow(hwnd);
        return dpi == 0 ? 1f : dpi / 96f;
    }

    public static Color ScreenPixel(Point point)
    {
        var dc = Native.GetDC(IntPtr.Zero);
        try
        {
            var pixel = Native.GetPixel(dc, point.X, point.Y);
            return Color.FromArgb(
                (int)(pixel & 0xFF),
                (int)((pixel >> 8) & 0xFF),
                (int)((pixel >> 16) & 0xFF)
            );
        }
        finally
        {
            _ = Native.ReleaseDC(IntPtr.Zero, dc);
        }
    }

    public static Rectangle WorkArea(IntPtr hwnd) => MonitorInfo(hwnd).rcWork.ToRectangle();

    public static Rectangle MonitorBounds(IntPtr hwnd) => MonitorInfo(hwnd).rcMonitor.ToRectangle();

    public static Rectangle MaximizedBounds(IntPtr monitorAnchor)
    {
        var dpi = Native.GetDpiForWindow(monitorAnchor);
        if (dpi == 0)
            dpi = 96;
        var padding = Native.GetSystemMetricsForDpi(Native.SM_CXPADDEDBORDER, dpi);
        var x = Native.GetSystemMetricsForDpi(Native.SM_CXFRAME, dpi) + padding;
        var y = Native.GetSystemMetricsForDpi(Native.SM_CYFRAME, dpi) + padding;
        return Rectangle.Inflate(WorkArea(monitorAnchor), x, y);
    }

    static Native.MONITORINFO MonitorInfo(IntPtr hwnd)
    {
        var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(
            Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST),
            ref info
        );
        return info;
    }

    public static Rectangle VisibleBounds(IntPtr hwnd)
    {
        Native.GetWindowRect(hwnd, out var outer);
        var measurable =
            Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd) && !Native.IsZoomed(hwnd);
        if (
            measurable
            && Native.DwmGetWindowAttribute(
                hwnd,
                Native.DWMWA_EXTENDED_FRAME_BOUNDS,
                out Native.RECT inner,
                Marshal.SizeOf<Native.RECT>()
            ) == 0
        )
        {
            lastMargins = margins[hwnd] = new FrameMargins(
                inner.Left - outer.Left,
                inner.Top - outer.Top,
                outer.Right - inner.Right,
                outer.Bottom - inner.Bottom
            );
            return inner.ToRectangle();
        }
        var known = MarginsOf(hwnd);
        return Rectangle.FromLTRB(
            outer.Left + known.Left,
            outer.Top + known.Top,
            outer.Right - known.Right,
            outer.Bottom - known.Bottom
        );
    }

    public static void SetVisibleBounds(
        IntPtr hwnd,
        Rectangle bounds,
        IntPtr insertAfter,
        uint flags
    )
    {
        var known = MarginsOf(hwnd);
        Native.SetWindowPos(
            hwnd,
            insertAfter,
            bounds.Left - known.Left,
            bounds.Top - known.Top,
            bounds.Width + known.Left + known.Right,
            bounds.Height + known.Top + known.Bottom,
            flags
        );
    }

    public static void Forget(IntPtr hwnd) => margins.Remove(hwnd);

    static FrameMargins MarginsOf(IntPtr hwnd) =>
        margins.TryGetValue(hwnd, out var known) ? known : lastMargins;

    public static string ClassName(IntPtr hwnd)
    {
        var buffer = new char[64];
        var length = Native.GetClassName(hwnd, buffer, buffer.Length);
        return new string(buffer, 0, length);
    }
}
