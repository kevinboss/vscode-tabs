namespace VsCodeTabs;

internal sealed class TabHover : Overlay
{
    const float FontDip = 12f;
    const int LineDip = 19;
    const int PaddingXDip = 8;
    const int PaddingYDip = 2;
    const int RadiusDip = 3;
    const int GapDip = 8;
    const int PointerDip = 4;
    const int ShadowDip = 12;
    const int ShadowLayerAlpha = 2;
    const int MaxWidthDip = 700;

    readonly Canvas shapes = new(transparent: true) { HighQualityPixelOffset = true };
    readonly Canvas text = new(transparent: false);

    public bool Showing { get; private set; }

    public void ShowBelow(Rectangle tab, string label, Palette palette, float scale)
    {
        int S(float value) => Math.Max(1, (int)Math.Round(value * scale));
        var fontSize = FontDip * scale;
        var border = S(1);
        var paddingX = S(PaddingXDip);
        var textWidth = Math.Min(
            LabelText.Width(label, fontSize),
            S(MaxWidthDip) - 2 * (paddingX + border)
        );
        var card = new Size(
            textWidth + 2 * (paddingX + border),
            S(LineDip) + 2 * (S(PaddingYDip) + border)
        );
        var shadow = S(ShadowDip);
        var area = Win.WorkAreaOf(tab);
        var left = Math.Clamp(
            tab.Left + (tab.Width - card.Width) / 2,
            area.Left,
            Math.Max(area.Left, area.Right - card.Width)
        );
        var bounds = new Rectangle(
            left - shadow,
            tab.Bottom + S(GapDip) - shadow,
            card.Width + 2 * shadow,
            card.Height + 2 * shadow
        );

        using var canvas = new Dib(bounds.Width, bounds.Height);
        var body = new RectangleF(shadow, shadow, card.Width, card.Height);
        var inner = RectangleF.Inflate(body, -border, -border);
        var radius = S(RadiusDip);
        var pointerX = tab.Left + tab.Width / 2f - bounds.Left;
        var pointer = S(PointerDip);

        shapes.Begin(canvas.Dc, bounds.Size);
        shapes.Clear(Color.Transparent);
        var layer = Color.FromArgb(ShadowLayerAlpha, Color.Black);
        for (var spread = shadow; spread >= 1; spread--)
            shapes.FillRoundedRectangle(
                RectangleF.Inflate(body, spread, spread),
                radius + spread,
                layer
            );
        shapes.FillRoundedRectangle(body, radius, palette.CardBorder);
        shapes.FillPolygon(Pointer(pointerX, body.Top, pointer, 0), palette.CardBorder);
        shapes.FillRoundedRectangle(inner, Math.Max(0, radius - border), palette.CardBackground);
        shapes.FillPolygon(Pointer(pointerX, body.Top, pointer, border), palette.CardBackground);
        shapes.End();

        using var labelCanvas = new Dib(Math.Max(1, textWidth), (int)inner.Height);
        var labelSize = new Size(labelCanvas.Width, labelCanvas.Height);
        text.Begin(labelCanvas.Dc, labelSize);
        text.Clear(palette.CardBackground);
        text.DrawText([
            new TextRun(label, fontSize, new Rectangle(Point.Empty, labelSize), palette.CardText),
        ]);
        text.End();
        labelCanvas.MakeOpaque();
        CopyInto(canvas, labelCanvas, (int)inner.Left + paddingX, (int)inner.Top);

        Layered.Present(Handle, canvas, bounds);
        Showing = true;
    }

    public void HideCard()
    {
        if (!Showing)
            return;
        Showing = false;
        HideOverlay();
    }

    protected override void Dispose(bool disposing)
    {
        shapes.Dispose();
        text.Dispose();
        base.Dispose(disposing);
    }

    static void CopyInto(Dib target, Dib source, int x, int y)
    {
        var area = Rectangle.Intersect(
            new Rectangle(x, y, source.Width, source.Height),
            new Rectangle(0, 0, target.Width, target.Height)
        );
        for (var row = area.Top; row < area.Bottom; row++)
            source
                .Row(row - y)
                .Slice(area.Left - x, area.Width)
                .CopyTo(target.Row(row).Slice(area.Left, area.Width));
    }

    static PointF[] Pointer(float x, float top, float size, float inset)
    {
        var apex = top - size + inset * MathF.Sqrt(2);
        var halfWidth = top + inset - apex;
        return
        [
            new PointF(x - halfWidth, top + inset),
            new PointF(x, apex),
            new PointF(x + halfWidth, top + inset),
        ];
    }
}
