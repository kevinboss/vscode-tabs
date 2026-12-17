using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal static unsafe class Layered
{
    public static void Present(HWND handle, Dib canvas, Rectangle bounds)
    {
        var screenDc = PInvoke.GetDC(default);
        try
        {
            var destination = bounds.Location;
            var size = new SIZE(bounds.Width, bounds.Height);
            var source = Point.Empty;
            var blend = new BLENDFUNCTION
            {
                BlendOp = (byte)PInvoke.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = (byte)PInvoke.AC_SRC_ALPHA,
            };
            _ = PInvoke.UpdateLayeredWindow(
                handle,
                screenDc,
                &destination,
                &size,
                canvas.Dc,
                &source,
                default,
                &blend,
                UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA
            );
            _ = PInvoke.SetWindowPos(
                handle,
                HWND.HWND_TOPMOST,
                bounds.X,
                bounds.Y,
                bounds.Width,
                bounds.Height,
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
            );
        }
        finally
        {
            _ = PInvoke.ReleaseDC(default, screenDc);
        }
    }
}
