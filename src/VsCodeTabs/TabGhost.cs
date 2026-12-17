using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal sealed unsafe class TabGhost(TabLabel label, Palette palette, float scale, Size size)
    : Overlay
{
    const byte GhostAlpha = 230;

    readonly Canvas canvas = new(transparent: false);

    protected override void OnHandleCreated()
    {
        _ = PInvoke.SetLayeredWindowAttributes(
            Handle,
            default,
            GhostAlpha,
            LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA
        );
        _ = PInvoke.SetWindowPos(
            Handle,
            default,
            0,
            0,
            size.Width,
            size.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE
                | SET_WINDOW_POS_FLAGS.SWP_NOZORDER
                | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
        );
    }

    public void MoveTo(Point location) =>
        _ = PInvoke.SetWindowPos(
            Handle,
            HWND.HWND_TOPMOST,
            location.X,
            location.Y,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOSIZE
                | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
        );

    public void HideGhost() => HideOverlay();

    protected override LRESULT WndProc(uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == PInvoke.WM_ERASEBKGND)
            return (LRESULT)1;
        if (message != PInvoke.WM_PAINT)
            return base.WndProc(message, wParam, lParam);
        PAINTSTRUCT paint;
        var hdc = PInvoke.BeginPaint(Handle, &paint);
        try
        {
            Paint(hdc);
        }
        finally
        {
            _ = PInvoke.EndPaint(Handle, &paint);
        }
        return default;
    }

    protected override void Dispose(bool disposing)
    {
        canvas.Dispose();
        base.Dispose(disposing);
    }

    void Paint(HDC hdc)
    {
        var client = ClientSize;
        canvas.Begin(hdc, client);
        canvas.Clear(palette.Background);
        var bounds = new RectangleF(0, 0, client.Width - 1, client.Height - 1);
        canvas.FillRoundedRectangle(bounds, S(5), palette.Background);
        canvas.DrawRoundedRectangle(bounds, S(5), palette.ActiveBorder, 1);

        var nameBounds = Rectangle.FromLTRB(S(10), 0, client.Width - S(10), client.Height);
        var nameSize = LabelText.NameSize(scale);
        var runs = new List<TextRun> { new(label.Name, nameSize, nameBounds, palette.ActiveText) };
        if (label.Detail.Length > 0)
        {
            var nameWidth = LabelText.Width(label.Name, nameSize);
            var detailBounds = Rectangle.FromLTRB(
                nameBounds.Left + nameWidth + S(6),
                0,
                nameBounds.Right,
                client.Height
            );
            if (detailBounds.Width > S(12))
                runs.Add(
                    new TextRun(
                        label.Detail,
                        LabelText.DetailSize(scale),
                        detailBounds,
                        Palette.Detail(palette.ActiveText, palette.Background)
                    )
                );
        }
        canvas.DrawText(runs);
        canvas.End();
    }

    int S(int value) => (int)Math.Round(value * scale);
}
