using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VsCodeTabs;

internal readonly record struct TitleColors(Color Background, Color Foreground, Color Edge);

internal readonly record struct TitleBar(
    int Top,
    int Height,
    int LeftInset,
    int RightInset,
    TitleColors Colors,
    bool TextBeforeButtons = false
);

internal static class TitleBarProbe
{
    const int Tolerance = 30;
    const int ButtonGapDip = 60;

    public static TitleBar? Measure(
        IntPtr hwnd,
        Rectangle visible,
        float scale,
        Rectangle exclude,
        int textHeight = 0
    )
    {
        int S(int value) => (int)Math.Round(value * scale);

        Native.GetWindowRect(hwnd, out var outerRect);
        var outer = outerRect.ToRectangle();
        var originX = visible.Left - outer.Left;
        var originY = visible.Top - outer.Top;
        var width = visible.Width;
        var height = Math.Min(S(160), visible.Height);
        if (
            outer.Width <= 0
            || outer.Height <= 0
            || width <= S(200)
            || originX < 0
            || originY < 0
            || originX + width > outer.Width
            || originY + height > outer.Height
        )
            return null;

        var pixels = Capture(hwnd, outer.Size, new Rectangle(originX, originY, width, height));
        if (pixels is null)
            return null;
        int At(int x, int y) => pixels[y * width + x];

        var excludedLeft = exclude.IsEmpty ? -1 : exclude.Left - visible.Left;
        var excludedRight = exclude.IsEmpty ? -1 : exclude.Right - visible.Left;
        bool IsExcluded(int x) => x >= excludedLeft && x < excludedRight;
        var columns = Enumerable.Range(0, width).Where(x => !IsExcluded(x)).ToList();

        var probeRow = S(6);
        var background = columns
            .Select(x => At(x, probeRow))
            .GroupBy(pixel => pixel)
            .MaxBy(group => group.Count())!
            .Key;
        bool IsBackground(int pixel) => Distance(pixel, background) <= Tolerance;

        var candidates = columns.Where(x => IsBackground(At(x, probeRow))).ToList();
        if (candidates.Count == 0)
            return null;

        var top = Mode(
            candidates
                .Select(x =>
                {
                    var y = probeRow;
                    while (y > 0 && IsBackground(At(x, y - 1)))
                        y--;
                    return y;
                })
                .ToList()
        );

        var bottom = top + (CaptionHeight(At, width, height, top, S, IsBackground) ?? 0);
        if (bottom == top)
        {
            var heights = candidates
                .Select(x =>
                {
                    var y = probeRow;
                    while (y + 1 < height && IsBackground(At(x, y + 1)))
                        y++;
                    return y + 1 - top;
                })
                .Where(span => span >= S(16) && span <= S(60))
                .ToList();
            if (heights.Count == 0)
                return null;
            bottom = top + Mode(heights);
        }

        var occupied = new bool[width];
        foreach (var x in columns)
        {
            for (var y = top + S(2); y < bottom - S(2) && !occupied[x]; y++)
                occupied[x] = !IsBackground(At(x, y));
        }

        var leftEnd = 0;
        var gap = 0;
        for (var x = 0; x < Math.Min(width, S(160)) && gap <= S(24); x++)
        {
            if (occupied[x])
            {
                leftEnd = x + 1;
                gap = 0;
            }
            else if (leftEnd > 0)
            {
                gap++;
            }
        }

        var (rightStart, textSeen) = ButtonsStart(occupied, width, bottom - top, excludedRight, S);

        if (leftEnd == 0 || rightStart == width)
            return null;

        var edge =
            bottom < height
                ? Color.FromArgb(
                    Mode(Enumerable.Range(0, width).Select(x => At(x, bottom)).ToList())
                )
                : Color.Empty;

        var glyphs = columns
            .Where(x => x >= rightStart)
            .SelectMany(x => Enumerable.Range(top, bottom - top).Select(y => At(x, y)))
            .Where(pixel => !IsBackground(pixel))
            .ToList();
        var foreground = Color.Empty;
        if (glyphs.Count > 0)
        {
            var strongest = glyphs.Max(pixel => Distance(pixel, background));
            foreground = Color.FromArgb(
                Mode(
                    glyphs.Where(pixel => Distance(pixel, background) * 4 >= strongest * 3).ToList()
                )
            );
        }

        var coverText = textSeen || textHeight == bottom - top;
        var margin = coverText ? S(8) : Math.Max(S(ButtonGapDip) + S(8), (bottom - top) * 4 / 3);
        return new TitleBar(
            top,
            bottom - top,
            leftEnd + S(8),
            width - rightStart + margin,
            new TitleColors(Color.FromArgb(background), foreground, edge),
            textSeen
        );
    }

    internal static (int Start, bool TextSeen) ButtonsStart(
        bool[] occupied,
        int width,
        int barHeight,
        int stripEdge,
        Func<int, int> s
    )
    {
        var hole = Math.Max(s(4), barHeight / 6);
        var textWidth = barHeight * 3 / 2;
        var limit = Math.Max(width / 2, stripEdge);
        var start = width;
        var x = width - 1;
        while (x >= limit)
        {
            var gapStart = x;
            while (x >= limit && !occupied[x])
                x--;
            if (x < limit || gapStart - x > s(ButtonGapDip))
                break;
            var end = x;
            var left = x;
            var empty = 0;
            var runs = 1;
            while (x >= limit && empty <= hole)
            {
                if (occupied[x])
                {
                    if (empty > 0)
                        runs++;
                    left = x;
                    empty = 0;
                }
                else
                {
                    empty++;
                }
                x--;
            }
            var cut = x < limit && (limit == stripEdge ? occupied[limit] : empty <= hole);
            var clusterWidth = end - left + 1;
            if (clusterWidth > textWidth || (cut && runs >= 3 && clusterWidth > barHeight / 3))
                return (start, true);
            if (cut)
                break;
            start = left;
            x = left - 1;
        }
        return (start, false);
    }

    public static int? ScreenCaption(Rectangle window, int top, float scale, Color background)
    {
        int S(int value) => (int)Math.Round(value * scale);
        var region = new Rectangle(
            window.Right - S(28),
            window.Top,
            S(28),
            Math.Min(S(160), window.Height)
        );
        if (region.Width <= 0 || region.Height <= 0)
            return null;
        using var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(region.Location, Point.Empty, region.Size);
        var pixels = Pixels(bitmap, new Rectangle(Point.Empty, region.Size));
        var reference = background.ToArgb();
        return CaptionHeight(
            (x, y) => pixels[y * region.Width + x],
            region.Width,
            region.Height,
            top,
            S,
            pixel => Distance(pixel, reference) <= Tolerance
        );
    }

    internal static int? CaptionHeight(
        Func<int, int, int> at,
        int width,
        int height,
        int top,
        Func<int, int> s,
        Func<int, bool> isBackground
    )
    {
        bool HasGlyph(int y)
        {
            for (var x = width - s(28); x < width - s(18); x++)
            {
                if (x >= 0 && !isBackground(at(x, y)))
                    return true;
            }
            return false;
        }

        var glyphTop = top + s(3);
        if (glyphTop >= height || HasGlyph(glyphTop))
            return null;
        while (glyphTop < height && !HasGlyph(glyphTop))
            glyphTop++;
        var glyphBottom = glyphTop;
        while (glyphBottom + 1 < height && HasGlyph(glyphBottom + 1))
            glyphBottom++;
        if (glyphTop >= height || glyphBottom - glyphTop > s(16))
            return null;
        var caption = glyphTop + glyphBottom + 1 - 2 * top;
        return caption >= s(16) && top + caption <= height ? caption : null;
    }

    static int[]? Capture(IntPtr hwnd, Size size, Rectangle region)
    {
        using var bitmap = new Bitmap(
            Math.Min(size.Width, region.Right),
            Math.Min(size.Height, region.Bottom),
            PixelFormat.Format32bppRgb
        );
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var dc = graphics.GetHdc();
            try
            {
                if (!Native.PrintWindow(hwnd, dc, Native.PW_RENDERFULLCONTENT))
                    return null;
            }
            finally
            {
                graphics.ReleaseHdc(dc);
            }
        }
        return Pixels(bitmap, region);
    }

    static int[] Pixels(Bitmap bitmap, Rectangle region)
    {
        var data = bitmap.LockBits(region, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var pixels = new int[region.Width * region.Height];
            for (var y = 0; y < region.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * region.Width, region.Width);
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] |= unchecked((int)0xFF000000);
            return pixels;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    static int Distance(int a, int b) =>
        Math.Abs(((a >> 16) & 0xFF) - ((b >> 16) & 0xFF))
        + Math.Abs(((a >> 8) & 0xFF) - ((b >> 8) & 0xFF))
        + Math.Abs((a & 0xFF) - (b & 0xFF));

    static int Mode(List<int> values) =>
        values.GroupBy(value => value).MaxBy(group => group.Count())!.Key;
}
