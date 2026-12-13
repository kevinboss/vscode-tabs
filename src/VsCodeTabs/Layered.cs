namespace VsCodeTabs;

internal static class Layered
{
    public static void Present(IntPtr handle, Bitmap canvas, Rectangle bounds)
    {
        var screenDc = Native.GetDC(IntPtr.Zero);
        var memoryDc = Native.CreateCompatibleDC(screenDc);
        var bitmap = canvas.GetHbitmap(Color.FromArgb(0));
        var previous = Native.SelectObject(memoryDc, bitmap);
        try
        {
            var destination = bounds.Location;
            var size = bounds.Size;
            var source = Point.Empty;
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            Native.UpdateLayeredWindow(
                handle,
                screenDc,
                ref destination,
                ref size,
                memoryDc,
                ref source,
                0,
                ref blend,
                Native.ULW_ALPHA
            );
            Native.SetWindowPos(
                handle,
                Native.HWND_TOPMOST,
                bounds.X,
                bounds.Y,
                bounds.Width,
                bounds.Height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW
            );
        }
        finally
        {
            Native.SelectObject(memoryDc, previous);
            Native.DeleteObject(bitmap);
            Native.DeleteDC(memoryDc);
            _ = Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
