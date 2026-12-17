using System.Buffers.Binary;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal static unsafe class TrayIcon
{
    public const uint CallbackMessage = PInvoke.WM_APP + 2;
    const uint IconId = 1;
    const nuint ExitCommand = 1;
    const uint ReturnCommand = 0x0100;
    const uint RightButton = 0x0002;

    static HICON icon;
    static string tip = "";
    static Action? exit;
    static bool shown;

    public static void Show(string text, Action onExit)
    {
        tip = text;
        exit = onExit;
        icon = LoadIcon();
        UiThread.TaskbarCreated += Add;
        Add();
    }

    public static void Hide()
    {
        if (!shown)
            return;
        UiThread.TaskbarCreated -= Add;
        var data = Data();
        _ = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, &data);
        _ = PInvoke.DestroyIcon(icon);
        shown = false;
    }

    internal static void Handle(HWND sink, uint mouseMessage)
    {
        if (mouseMessage != PInvoke.WM_RBUTTONUP)
            return;
        var menu = PInvoke.CreatePopupMenu();
        try
        {
            fixed (char* text = "Exit")
                _ = PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, ExitCommand, text);
            _ = PInvoke.GetCursorPos(out var cursor);
            _ = PInvoke.SetForegroundWindow(sink);
            var command = PInvoke.TrackPopupMenuEx(
                menu,
                ReturnCommand | RightButton,
                cursor.X,
                cursor.Y,
                sink,
                null
            );
            _ = PInvoke.PostMessage(sink, PInvoke.WM_NULL, 0, 0);
            if ((nuint)(int)command == ExitCommand)
                exit?.Invoke();
        }
        finally
        {
            _ = PInvoke.DestroyMenu(menu);
        }
    }

    static void Add()
    {
        var data = Data();
        data.uFlags =
            NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE
            | NOTIFY_ICON_DATA_FLAGS.NIF_ICON
            | NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = icon;
        data.szTip = tip;
        shown = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, &data);
    }

    static NOTIFYICONDATAW Data() =>
        new()
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = UiThread.Sink,
            uID = IconId,
        };

    static HICON LoadIcon()
    {
        var size = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON);
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("app.ico");
        if (stream is not null)
        {
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var loaded = FromIco(bytes, size);
            if (loaded != default)
                return loaded;
        }
        return PInvoke.LoadIcon(default, PInvoke.IDI_APPLICATION);
    }

    static HICON FromIco(ReadOnlySpan<byte> ico, int size)
    {
        if (ico.Length < 6)
            return default;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(ico[4..]);
        int bestOffset = -1,
            bestLength = 0,
            bestWidth = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = ico.Slice(6 + i * 16, 16);
            var width = entry[0] == 0 ? 256 : entry[0];
            var better =
                bestOffset < 0
                || (width >= size && (bestWidth < size || width < bestWidth))
                || (width < size && bestWidth < size && width > bestWidth);
            if (!better)
                continue;
            bestWidth = width;
            bestLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            bestOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
        }
        if (bestOffset < 0 || bestOffset + bestLength > ico.Length)
            return default;
        fixed (byte* image = ico[bestOffset..])
            return PInvoke.CreateIconFromResourceEx(
                image,
                (uint)bestLength,
                true,
                0x00030000,
                size,
                size,
                IMAGE_FLAGS.LR_DEFAULTCOLOR
            );
    }
}
