using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace AotProbe;

internal static unsafe class Program
{
    const byte GhostAlpha = 230;
    const uint TrayMessage = PInvoke.WM_APP + 1;
    const nuint FollowTimer = 1;
    const nuint ExitCommand = 1;
    const int ApplicationIconId = 32512;

    static readonly GhostRenderer Renderer = new();
    static Options options = null!;
    static HICON trayIcon;
    static bool painted;

    static int Main(string[] args)
    {
        options = Options.Parse(args);
        if (options.SnapshotPath is { } path)
        {
            Snapshot(path);
            return 0;
        }
        return Run();
    }

    static void Snapshot(string path)
    {
        var info = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = options.Width,
                biHeight = -options.Height,
                biPlanes = 1,
                biBitCount = 32,
            },
        };
        void* bits;
        var dc = PInvoke.CreateCompatibleDC(default);
        var bitmap = PInvoke.CreateDIBSection(
            dc,
            &info,
            DIB_USAGE.DIB_RGB_COLORS,
            &bits,
            default,
            0
        );
        var previous = PInvoke.SelectObject(dc, bitmap);
        try
        {
            Paint(dc);
            Png.WriteBgr(
                path,
                new ReadOnlySpan<byte>(bits, options.Width * options.Height * 4),
                options.Width,
                options.Height
            );
        }
        finally
        {
            _ = PInvoke.SelectObject(dc, previous);
            _ = PInvoke.DeleteObject(bitmap);
            _ = PInvoke.DeleteDC(dc);
        }
    }

    static int Run()
    {
        var instance = PInvoke.GetModuleHandle((PCWSTR)null);
        fixed (char* className = "AotProbeGhost")
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WindowProc,
                hInstance = instance,
                lpszClassName = className,
            };
            if (PInvoke.RegisterClassEx(windowClass) == 0)
                return Marshal.GetLastPInvokeError();

            var hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_NOACTIVATE
                    | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
                    | WINDOW_EX_STYLE.WS_EX_LAYERED
                    | WINDOW_EX_STYLE.WS_EX_TRANSPARENT
                    | WINDOW_EX_STYLE.WS_EX_TOPMOST,
                className,
                className,
                WINDOW_STYLE.WS_POPUP,
                0,
                0,
                options.Width,
                options.Height,
                default,
                default,
                instance,
                null
            );
            _ = PInvoke.SetLayeredWindowAttributes(
                hwnd,
                default,
                GhostAlpha,
                LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA
            );
            FollowCursor(hwnd);
            _ = PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            _ = PInvoke.SetTimer(hwnd, FollowTimer, 10, null);
            AddTrayIcon(hwnd, instance);
        }

        MSG message;
        while (PInvoke.GetMessage(&message, default, 0, 0) > 0)
        {
            _ = PInvoke.TranslateMessage(&message);
            _ = PInvoke.DispatchMessage(&message);
        }
        return (int)message.wParam.Value;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT WindowProc(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case PInvoke.WM_PAINT:
                PAINTSTRUCT paint;
                var hdc = PInvoke.BeginPaint(hwnd, &paint);
                Paint(hdc);
                _ = PInvoke.EndPaint(hwnd, &paint);
                if (!painted && options.ExitAfterPaint)
                    _ = PInvoke.PostMessage(hwnd, PInvoke.WM_CLOSE, 0, 0);
                painted = true;
                return default;
            case PInvoke.WM_TIMER when wParam.Value == FollowTimer:
                FollowCursor(hwnd);
                return default;
            case TrayMessage
                when (uint)lParam.Value is PInvoke.WM_RBUTTONUP or PInvoke.WM_LBUTTONUP:
                ShowTrayMenu(hwnd);
                return default;
            case PInvoke.WM_COMMAND when wParam.Value == ExitCommand:
                _ = PInvoke.DestroyWindow(hwnd);
                return default;
            case PInvoke.WM_DESTROY:
                _ = PInvoke.KillTimer(hwnd, FollowTimer);
                RemoveTrayIcon(hwnd);
                PInvoke.PostQuitMessage(0);
                return default;
        }
        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }

    static void Paint(HDC hdc) =>
        Renderer.Draw(
            hdc,
            options.Width,
            options.Height,
            options.Scale,
            options.Name,
            options.Detail,
            GhostStyle.DarkModern
        );

    static void FollowCursor(HWND hwnd)
    {
        _ = PInvoke.GetCursorPos(out var cursor);
        _ = PInvoke.SetWindowPos(
            hwnd,
            HWND.HWND_TOPMOST,
            cursor.X + 12,
            cursor.Y + 16,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOSIZE
                | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
        );
    }

    static void AddTrayIcon(HWND hwnd, HMODULE instance)
    {
        var size = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON);
        var icon = PInvoke.LoadImage(
            instance,
            (PCWSTR)(char*)ApplicationIconId,
            GDI_IMAGE_TYPE.IMAGE_ICON,
            size,
            size,
            0
        );
        if (icon == default)
            icon = PInvoke.LoadImage(
                default,
                (PCWSTR)(char*)ApplicationIconId,
                GDI_IMAGE_TYPE.IMAGE_ICON,
                0,
                0,
                IMAGE_FLAGS.LR_DEFAULTSIZE | IMAGE_FLAGS.LR_SHARED
            );
        trayIcon = (HICON)icon.Value;
        var data = TrayData(hwnd);
        data.uFlags =
            NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE
            | NOTIFY_ICON_DATA_FLAGS.NIF_ICON
            | NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.uCallbackMessage = TrayMessage;
        data.hIcon = trayIcon;
        data.szTip = "AOT probe";
        _ = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, &data);
    }

    static void RemoveTrayIcon(HWND hwnd)
    {
        var data = TrayData(hwnd);
        _ = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, &data);
    }

    static NOTIFYICONDATAW TrayData(HWND hwnd) =>
        new()
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = hwnd,
            uID = 1,
        };

    static void ShowTrayMenu(HWND hwnd)
    {
        var menu = PInvoke.CreatePopupMenu();
        fixed (char* text = "Exit")
            _ = PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, ExitCommand, text);
        _ = PInvoke.GetCursorPos(out var cursor);
        _ = PInvoke.SetForegroundWindow(hwnd);
        var command = PInvoke.TrackPopupMenu(
            menu,
            TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON | TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD,
            cursor.X,
            cursor.Y,
            0,
            hwnd,
            null
        );
        _ = PInvoke.DestroyMenu(menu);
        if (command != 0)
            _ = PInvoke.PostMessage(hwnd, PInvoke.WM_COMMAND, (nuint)(int)command, 0);
    }
}

internal sealed record Options(
    string Name,
    string Detail,
    float Scale,
    int Width,
    int Height,
    string? SnapshotPath,
    bool ExitAfterPaint
)
{
    public static Options Parse(string[] args)
    {
        string Value(string flag, string fallback)
        {
            var index = Array.IndexOf(args, flag);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
        }

        var systemDpi = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393)
            ? PInvoke.GetDpiForSystem()
            : 96u;
        var scale = float.Parse(
            Value("--scale", (systemDpi / 96f).ToString(CultureInfo.InvariantCulture)),
            CultureInfo.InvariantCulture
        );
        return new Options(
            Value("--name", "billing-api"),
            Value("--detail", "feature/TAX-413"),
            scale,
            (int)
                Math.Round(
                    int.Parse(Value("--width", "180"), CultureInfo.InvariantCulture) * scale
                ),
            (int)
                Math.Round(
                    int.Parse(Value("--height", "28"), CultureInfo.InvariantCulture) * scale
                ),
            args.Contains("--snapshot") ? Value("--snapshot", "ghost.png") : null,
            args.Contains("--exit-after-paint")
        );
    }
}
