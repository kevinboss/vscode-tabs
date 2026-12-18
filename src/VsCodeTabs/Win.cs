using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal readonly record struct FrameMargins(int Left, int Top, int Right, int Bottom);

internal static unsafe class Win
{
    static readonly Dictionary<uint, (HANDLE Handle, string? Path)> processPaths = [];
    static readonly Dictionary<HWND, FrameMargins> margins = [];
    static readonly Lock marginsGate = new();
    static FrameMargins lastMargins;

    public static bool IsVsCodeMain(HWND hwnd, bool includeStashed = false) =>
        IsVsCodeFrame(hwnd) && (includeStashed || !IsStashed(hwnd)) && !IsCloaked(hwnd);

    public static bool IsVsCodeFrame(HWND hwnd)
    {
        if (!PInvoke.IsWindow(hwnd) || ClassName(hwnd) != "Chrome_WidgetWin_1")
            return false;
        if (PInvoke.GetWindow(hwnd, GET_WINDOW_CMD.GW_OWNER) != default)
            return false;
        if ((Style(hwnd) & (long)WINDOW_STYLE.WS_THICKFRAME) == 0)
            return false;
        return string.Equals(
            Path.GetFileName(ProcessPath(hwnd)),
            "Code.exe",
            StringComparison.OrdinalIgnoreCase
        );
    }

    public static long Style(HWND hwnd) =>
        PInvoke.GetWindowLongPtr(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);

    public static long ExStyle(HWND hwnd) =>
        PInvoke.GetWindowLongPtr(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);

    public static void SetStyle(HWND hwnd, long style) =>
        PInvoke.SetWindowLongPtr(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE, (nint)style);

    public static void SetExStyle(HWND hwnd, long exStyle) =>
        PInvoke.SetWindowLongPtr(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (nint)exStyle);

    public static bool IsStashed(HWND hwnd) =>
        (ExStyle(hwnd) & (long)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) != 0;

    public static void SetToolWindow(HWND hwnd, bool value)
    {
        var exStyle = ExStyle(hwnd);
        SetExStyle(
            hwnd,
            value
                ? exStyle | (long)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
                : exStyle & ~(long)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
        );
    }

    public static void RepairMaximizedFrame(HWND hwnd)
    {
        if (!PInvoke.IsZoomed(hwnd))
            return;
        _ = PInvoke.GetWindowRect(hwnd, out var outer);
        var client = Point.Empty;
        _ = PInvoke.ClientToScreen(hwnd, ref client);
        if (client.X != outer.left || client.Y != outer.top)
            return;
        _ = PInvoke.SetWindowPos(
            hwnd,
            default,
            0,
            0,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE
                | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
                | SET_WINDOW_POS_FLAGS.SWP_NOZORDER
                | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED
        );
    }

    public static Rectangle OuterBounds(HWND hwnd)
    {
        _ = PInvoke.GetWindowRect(hwnd, out var rect);
        return rect;
    }

    public static uint ThreadId(HWND hwnd) => PInvoke.GetWindowThreadProcessId(hwnd, null);

    public static uint ProcessId(HWND hwnd)
    {
        uint processId;
        _ = PInvoke.GetWindowThreadProcessId(hwnd, &processId);
        return processId;
    }

    public static string? ProcessPath(HWND hwnd)
    {
        uint processId;
        _ = PInvoke.GetWindowThreadProcessId(hwnd, &processId);
        if (processPaths.TryGetValue(processId, out var known))
        {
            if (PInvoke.WaitForSingleObject(known.Handle, 0) != WAIT_EVENT.WAIT_OBJECT_0)
                return known.Path;
            _ = PInvoke.CloseHandle(known.Handle);
            processPaths.Remove(processId);
        }
        var handle = PInvoke.OpenProcess(
            PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION
                | PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE,
            false,
            processId
        );
        if (handle == default)
            return null;
        var path = ImagePath(handle);
        processPaths[processId] = (handle, path);
        return path;
    }

    public static void ForgetExitedProcesses()
    {
        foreach (
            var (processId, known) in processPaths
                .Where(entry =>
                    PInvoke.WaitForSingleObject(entry.Value.Handle, 0) == WAIT_EVENT.WAIT_OBJECT_0
                )
                .ToList()
        )
        {
            _ = PInvoke.CloseHandle(known.Handle);
            processPaths.Remove(processId);
        }
    }

    public static string? ProcessPathOf(uint processId)
    {
        var handle = PInvoke.OpenProcess(
            PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION,
            false,
            processId
        );
        if (handle == default)
            return null;
        try
        {
            return ImagePath(handle);
        }
        finally
        {
            _ = PInvoke.CloseHandle(handle);
        }
    }

    static string? ImagePath(HANDLE handle)
    {
        const int Capacity = 1024;
        var buffer = stackalloc char[Capacity];
        var size = (uint)Capacity;
        return PInvoke.QueryFullProcessImageName(
            handle,
            PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32,
            buffer,
            &size
        )
            ? new string(buffer, 0, (int)size)
            : null;
    }

    public static string Title(HWND hwnd)
    {
        var capacity = PInvoke.GetWindowTextLength(hwnd) + 1;
        var buffer = capacity <= 512 ? stackalloc char[capacity] : new char[capacity];
        fixed (char* text = buffer)
            return new string(text, 0, PInvoke.GetWindowText(hwnd, text, capacity));
    }

    /// <summary>Whether Windows hides the window, for example on another virtual desktop. A window its own process cloaked counts as shown.</summary>
    public static bool IsCloaked(HWND hwnd) => (Cloaked(hwnd) & ~PInvoke.DWM_CLOAKED_APP) != 0;

    public static bool IsCloakedByOwner(HWND hwnd) =>
        (Cloaked(hwnd) & PInvoke.DWM_CLOAKED_APP) != 0;

    static uint Cloaked(HWND hwnd)
    {
        uint cloaked;
        return PInvoke
            .DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint))
            .Succeeded
            ? cloaked
            : 0;
    }

    public static int TopBorder(HWND hwnd)
    {
        if (PInvoke.IsZoomed(hwnd))
            return 0;
        int thickness;
        return PInvoke
            .DwmGetWindowAttribute(
                hwnd,
                DWMWINDOWATTRIBUTE.DWMWA_VISIBLE_FRAME_BORDER_THICKNESS,
                &thickness,
                sizeof(int)
            )
            .Succeeded
            ? thickness
            : 1;
    }

    public static float Scale(HWND hwnd)
    {
        var dpi = PInvoke.GetDpiForWindow(hwnd);
        return dpi == 0 ? 1f : dpi / 96f;
    }

    public static Color ScreenPixel(Point point)
    {
        var dc = PInvoke.GetDC(default);
        try
        {
            var pixel = PInvoke.GetPixel(dc, point.X, point.Y).Value;
            return Color.FromArgb(
                (int)(pixel & 0xFF),
                (int)((pixel >> 8) & 0xFF),
                (int)((pixel >> 16) & 0xFF)
            );
        }
        finally
        {
            _ = PInvoke.ReleaseDC(default, dc);
        }
    }

    public static Rectangle WorkArea(HWND hwnd) => MonitorInfo(hwnd).rcWork;

    public static Rectangle MonitorBounds(HWND hwnd) => MonitorInfo(hwnd).rcMonitor;

    public static Rectangle WorkAreaOf(Rectangle area)
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        _ = PInvoke.GetMonitorInfo(
            PInvoke.MonitorFromRect(area, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST),
            ref info
        );
        return info.rcWork;
    }

    public static Rectangle MaximizedBounds(HWND monitorAnchor)
    {
        var dpi = PInvoke.GetDpiForWindow(monitorAnchor);
        if (dpi == 0)
            dpi = 96;
        var padding = PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXPADDEDBORDER, dpi);
        var x = PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXFRAME, dpi) + padding;
        var y = PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CYFRAME, dpi) + padding;
        return Rectangle.Inflate(WorkArea(monitorAnchor), x, y);
    }

    static MONITORINFO MonitorInfo(HWND hwnd)
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        _ = PInvoke.GetMonitorInfo(
            PInvoke.MonitorFromWindow(hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST),
            ref info
        );
        return info;
    }

    public static Rectangle VisibleBounds(HWND hwnd)
    {
        _ = PInvoke.GetWindowRect(hwnd, out var outer);
        var measurable =
            PInvoke.IsWindowVisible(hwnd) && !PInvoke.IsIconic(hwnd) && !PInvoke.IsZoomed(hwnd);
        RECT inner;
        if (
            measurable
            && PInvoke
                .DwmGetWindowAttribute(
                    hwnd,
                    DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS,
                    &inner,
                    (uint)sizeof(RECT)
                )
                .Succeeded
        )
        {
            var measured = new FrameMargins(
                inner.left - outer.left,
                inner.top - outer.top,
                outer.right - inner.right,
                outer.bottom - inner.bottom
            );
            lock (marginsGate)
                lastMargins = margins[hwnd] = measured;
            return inner;
        }
        var known = MarginsOf(hwnd);
        return Rectangle.FromLTRB(
            outer.left + known.Left,
            outer.top + known.Top,
            outer.right - known.Right,
            outer.bottom - known.Bottom
        );
    }

    public static void SetVisibleBounds(
        HWND hwnd,
        Rectangle bounds,
        HWND insertAfter,
        SET_WINDOW_POS_FLAGS flags
    )
    {
        var known = MarginsOf(hwnd);
        _ = PInvoke.SetWindowPos(
            hwnd,
            insertAfter,
            bounds.Left - known.Left,
            bounds.Top - known.Top,
            bounds.Width + known.Left + known.Right,
            bounds.Height + known.Top + known.Bottom,
            flags
        );
    }

    public static void Forget(HWND hwnd)
    {
        lock (marginsGate)
            margins.Remove(hwnd);
    }

    static FrameMargins MarginsOf(HWND hwnd)
    {
        lock (marginsGate)
            return margins.TryGetValue(hwnd, out var known) ? known : lastMargins;
    }

    public static string ClassName(HWND hwnd)
    {
        var buffer = stackalloc char[64];
        return new string(buffer, 0, PInvoke.GetClassName(hwnd, buffer, 64));
    }
}
