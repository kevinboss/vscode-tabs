using System.Collections.Concurrent;
using System.Numerics;
using Vortice;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using D2DFactoryType = Vortice.Direct2D1.FactoryType;
using DWriteFactoryType = Vortice.DirectWrite.FactoryType;

namespace VsCodeTabs;

internal readonly record struct TextRun(string Text, float Size, Rectangle Bounds, Color Color);

internal static class LabelText
{
    const string FontFamily = "Segoe UI";
    const int MaxCachedWidths = 1024;

    static readonly IDWriteFactory WriteFactory = DWrite.DWriteCreateFactory<IDWriteFactory>(
        DWriteFactoryType.Shared
    );
    static readonly ID2D1Factory DrawFactory = D2D1.D2D1CreateFactory<ID2D1Factory>(
        D2DFactoryType.MultiThreaded
    );
    static readonly ConcurrentDictionary<float, IDWriteTextFormat> Formats = new();
    static readonly ConcurrentDictionary<(string Text, float Size), int> Widths = new();
    static ID2D1DCRenderTarget? target;

    public static float NameSize(float scale) => 13f * scale;

    public static float DetailSize(float scale) => 12f * scale;

    public static int Width(string text, float size)
    {
        if (text.Length == 0)
            return 0;
        if (Widths.TryGetValue((text, size), out var cached))
            return cached;
        using var layout = WriteFactory.CreateTextLayout(
            text,
            TextFormat(size),
            float.MaxValue,
            float.MaxValue
        );
        var width = (int)Math.Ceiling(layout.Metrics.WidthIncludingTrailingWhitespace);
        if (Widths.Count >= MaxCachedWidths)
            Widths.Clear();
        Widths[(text, size)] = width;
        return width;
    }

    public static void Draw(Graphics graphics, Size client, IReadOnlyList<TextRun> runs)
    {
        if (runs.Count == 0 || client.Width <= 0 || client.Height <= 0)
            return;
        var hdc = graphics.GetHdc();
        try
        {
            target ??= CreateTarget();
            target.BindDC(hdc, new RawRect(0, 0, client.Width, client.Height));
            target.BeginDraw();
            foreach (var run in runs)
            {
                if (run.Bounds.Width <= 0 || run.Text.Length == 0)
                    continue;
                using var layout = WriteFactory.CreateTextLayout(
                    run.Text,
                    TextFormat(run.Size),
                    run.Bounds.Width,
                    run.Bounds.Height
                );
                using var brush = target.CreateSolidColorBrush(
                    new Vortice.Mathematics.Color4(
                        run.Color.R / 255f,
                        run.Color.G / 255f,
                        run.Color.B / 255f,
                        1f
                    )
                );
                target.DrawTextLayout(
                    new Vector2(run.Bounds.X, run.Bounds.Y),
                    layout,
                    brush,
                    DrawTextOptions.Clip
                );
            }
            if (
                target.EndDraw(out _, out _).Code
                == Vortice.Direct2D1.ResultCode.RecreateTarget.Code
            )
            {
                target.Dispose();
                target = null;
            }
        }
        finally
        {
            graphics.ReleaseHdc(hdc);
        }
    }

    static ID2D1DCRenderTarget CreateTarget()
    {
        var properties = new RenderTargetProperties(
            RenderTargetType.Default,
            new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore),
            96f,
            96f,
            RenderTargetUsage.GdiCompatible,
            FeatureLevel.Default
        );
        var created = DrawFactory.CreateDCRenderTarget(properties);
        created.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Cleartype;
        return created;
    }

    static IDWriteTextFormat TextFormat(float size) => Formats.GetOrAdd(size, CreateFormat);

    static IDWriteTextFormat CreateFormat(float size)
    {
        var format = WriteFactory.CreateTextFormat(
            FontFamily,
            null!,
            FontWeight.Normal,
            Vortice.DirectWrite.FontStyle.Normal,
            FontStretch.Normal,
            size,
            ""
        );
        format.WordWrapping = WordWrapping.NoWrap;
        format.ParagraphAlignment = ParagraphAlignment.Center;
        format.TextAlignment = TextAlignment.Leading;
        using var ellipsis = WriteFactory.CreateEllipsisTrimmingSign(format);
        format.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, ellipsis);
        return format;
    }
}
