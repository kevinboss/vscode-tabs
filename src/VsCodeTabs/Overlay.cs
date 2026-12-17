using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal abstract class Overlay()
    : Win32Window(
        WINDOW_EX_STYLE.WS_EX_NOACTIVATE
            | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
            | WINDOW_EX_STYLE.WS_EX_LAYERED
            | WINDOW_EX_STYLE.WS_EX_TRANSPARENT
            | WINDOW_EX_STYLE.WS_EX_TOPMOST
    )
{
    public void HideOverlay()
    {
        if (IsHandleCreated && PInvoke.IsWindowVisible(Handle))
            _ = PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_HIDE);
    }
}
