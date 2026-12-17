namespace VsCodeTabs;

internal sealed class Cover : Overlay
{
    Cover() { }

    public static Cover? Over(Rectangle bounds, Rectangle hole)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return null;

        using var canvas = new Dib(bounds.Width, bounds.Height);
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

        var cover = new Cover();
        Layered.Present(cover.Handle, canvas, bounds);
        return cover;
    }
}
