using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VsCodeTabs;

internal sealed class TabHover : Form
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

    public TabHover()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |=
                Native.WS_EX_NOACTIVATE
                | Native.WS_EX_TOOLWINDOW
                | Native.WS_EX_LAYERED
                | Native.WS_EX_TRANSPARENT
                | Native.WS_EX_TOPMOST;
            return parameters;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public bool Showing { get; private set; }

    public void ShowBelow(Rectangle tab, string text, Palette palette, float scale)
    {
        int S(float value) => Math.Max(1, (int)Math.Round(value * scale));
        var fontSize = FontDip * scale;
        var border = S(1);
        var paddingX = S(PaddingXDip);
        var textWidth = Math.Min(
            LabelText.Width(text, fontSize),
            S(MaxWidthDip) - 2 * (paddingX + border)
        );
        var card = new Size(
            textWidth + 2 * (paddingX + border),
            S(LineDip) + 2 * (S(PaddingYDip) + border)
        );
        var shadow = S(ShadowDip);
        var area = Screen.FromRectangle(tab).WorkingArea;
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

        using var canvas = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(canvas))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var body = new RectangleF(shadow, shadow, card.Width, card.Height);
            var radius = S(RadiusDip);
            var pointerX = tab.Left + tab.Width / 2f - bounds.Left;
            var pointer = S(PointerDip);

            using (var layer = new SolidBrush(Color.FromArgb(ShadowLayerAlpha, Color.Black)))
            {
                for (var spread = shadow; spread >= 1; spread--)
                {
                    using var path = Rounded(
                        RectangleF.Inflate(body, spread, spread),
                        radius + spread
                    );
                    graphics.FillPath(layer, path);
                }
            }

            using (var outline = new SolidBrush(palette.CardBorder))
            using (var path = Rounded(body, radius))
            {
                graphics.FillPath(outline, path);
                graphics.FillPolygon(outline, Pointer(pointerX, body.Top, pointer, 0));
            }

            var inner = RectangleF.Inflate(body, -border, -border);
            using (var fill = new SolidBrush(palette.CardBackground))
            using (var path = Rounded(inner, Math.Max(0, radius - border)))
            {
                graphics.FillPath(fill, path);
                graphics.FillPolygon(fill, Pointer(pointerX, body.Top, pointer, border));
            }

            using var label = new Bitmap(
                Math.Max(1, textWidth),
                (int)inner.Height,
                PixelFormat.Format32bppRgb
            );
            using (var labelGraphics = Graphics.FromImage(label))
            {
                labelGraphics.Clear(palette.CardBackground);
                LabelText.Draw(
                    labelGraphics,
                    label.Size,
                    [
                        new TextRun(
                            text,
                            fontSize,
                            new Rectangle(0, 0, label.Width, label.Height),
                            palette.CardText
                        ),
                    ]
                );
            }
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.DrawImageUnscaled(label, (int)inner.Left + paddingX, (int)inner.Top);
        }

        Layered.Present(Handle, canvas, bounds);
        Showing = true;
    }

    public void HideCard()
    {
        if (!Showing)
            return;
        Showing = false;
        Native.ShowWindow(Handle, Native.SW_HIDE);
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

    static GraphicsPath Rounded(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
