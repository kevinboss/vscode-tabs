namespace VsCodeTabs;

internal sealed class Cover : Overlay
{
    Cover() { }

    /// <summary>Copies the screen behind <paramref name="bounds"/>, leaving <paramref name="hole"/> transparent. Runs on any thread.</summary>
    public static Dib? Capture(Rectangle bounds, Rectangle hole)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return null;

        var canvas = new Dib(bounds.Width, bounds.Height);
        canvas.CopyFromScreen(bounds.X, bounds.Y);
        canvas.MakeOpaque();
        if (!hole.IsEmpty)
        {
            var clear = Rectangle.Intersect(
                hole with
                {
                    X = hole.X - bounds.X,
                    Y = hole.Y - bounds.Y,
                },
                new Rectangle(0, 0, canvas.Width, canvas.Height)
            );
            for (var y = clear.Top; y < clear.Bottom; y++)
                canvas.Row(y).Slice(clear.Left, clear.Width).Clear();
        }
        return canvas;
    }

    public static Cover Show(Dib canvas, Rectangle bounds)
    {
        var cover = new Cover();
        Layered.Present(cover.Handle, canvas, bounds);
        return cover;
    }
}
