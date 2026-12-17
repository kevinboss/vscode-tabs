using System.Collections.Concurrent;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;

namespace VsCodeTabs;

internal readonly record struct TextRun(string Text, float Size, Rectangle Bounds, Color Color);

internal static unsafe class LabelText
{
    const string FontFamily = "Segoe UI";
    const int MaxCachedWidths = 1024;

    static readonly ConcurrentDictionary<float, nint> Formats = new();
    static readonly ConcurrentDictionary<(string Text, float Size), int> Widths = new();

    public static float NameSize(float scale) => 13f * scale;

    public static float DetailSize(float scale) => 12f * scale;

    public static int Width(string text, float size)
    {
        if (text.Length == 0)
            return 0;
        if (Widths.TryGetValue((text, size), out var cached))
            return cached;
        var layout = Layout(text, size, float.MaxValue, float.MaxValue);
        DWRITE_TEXT_METRICS metrics;
        try
        {
            layout->GetMetrics(&metrics);
        }
        finally
        {
            layout->Release();
        }
        var width = (int)Math.Ceiling(metrics.widthIncludingTrailingWhitespace);
        if (Widths.Count >= MaxCachedWidths)
            Widths.Clear();
        Widths[(text, size)] = width;
        return width;
    }

    public static void Draw(Canvas canvas, IReadOnlyList<TextRun> runs)
    {
        var target = canvas.Target;
        foreach (var run in runs)
        {
            if (run.Bounds.Width <= 0 || run.Text.Length == 0)
                continue;
            var layout = Layout(run.Text, run.Size, run.Bounds.Width, run.Bounds.Height);
            try
            {
                target->DrawTextLayout(
                    new D2D_POINT_2F { x = run.Bounds.X, y = run.Bounds.Y },
                    layout,
                    canvas.Brush(Color.FromArgb(255, run.Color)),
                    D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP
                );
            }
            finally
            {
                layout->Release();
            }
        }
    }

    static IDWriteTextLayout* Layout(string text, float size, float width, float height)
    {
        IDWriteTextLayout* layout;
        fixed (char* chars = text)
            Direct2D.Write->CreateTextLayout(
                chars,
                (uint)text.Length,
                Format(size),
                width,
                height,
                &layout
            );
        return layout;
    }

    static IDWriteTextFormat* Format(float size) =>
        (IDWriteTextFormat*)Formats.GetOrAdd(size, static size => (nint)CreateFormat(size));

    static IDWriteTextFormat* CreateFormat(float size)
    {
        IDWriteTextFormat* format;
        fixed (char* family = FontFamily)
        fixed (char* locale = "")
            Direct2D.Write->CreateTextFormat(
                family,
                null,
                DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
                DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL,
                DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL,
                size,
                locale,
                &format
            );
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        format->SetTextAlignment(DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING);
        IDWriteInlineObject* ellipsis;
        Direct2D.Write->CreateEllipsisTrimmingSign(format, &ellipsis);
        try
        {
            var trimming = new DWRITE_TRIMMING
            {
                granularity = DWRITE_TRIMMING_GRANULARITY.DWRITE_TRIMMING_GRANULARITY_CHARACTER,
            };
            format->SetTrimming(&trimming, ellipsis);
        }
        finally
        {
            ellipsis->Release();
        }
        return format;
    }
}
