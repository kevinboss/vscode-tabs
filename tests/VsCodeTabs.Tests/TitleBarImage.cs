using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VsCodeTabs.Tests;

sealed class TitleBarImage
{
    const int Tolerance = 30;
    const int ProbeRow = 6;

    readonly int[] pixels;
    readonly int background;

    TitleBarImage(int[] pixels, int width, int height)
    {
        this.pixels = pixels;
        Width = width;
        Height = height;
        background = Enumerable
            .Range(0, width)
            .Select(x => At(x, ProbeRow))
            .GroupBy(pixel => pixel)
            .MaxBy(group => group.Count())!
            .Key;
    }

    public int Width { get; }

    public int Height { get; }

    public static TitleBarImage Load(string fixture)
    {
        using var bitmap = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        var data = bitmap.LockBits(
            new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppRgb
        );
        try
        {
            var pixels = new int[bitmap.Width * bitmap.Height];
            for (var y = 0; y < bitmap.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * bitmap.Width, bitmap.Width);
            return new TitleBarImage(pixels, bitmap.Width, bitmap.Height);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    public int At(int x, int y) => pixels[y * Width + x];

    public bool IsBackground(int pixel) =>
        Math.Abs(((pixel >> 16) & 0xFF) - ((background >> 16) & 0xFF))
            + Math.Abs(((pixel >> 8) & 0xFF) - ((background >> 8) & 0xFF))
            + Math.Abs((pixel & 0xFF) - (background & 0xFF))
        <= Tolerance;

    public bool[] Occupied(int barHeight, int stripEdge)
    {
        var occupied = new bool[Width];
        for (var x = Math.Max(0, stripEdge); x < Width; x++)
        {
            for (var y = 2; y < barHeight - 2 && !occupied[x]; y++)
                occupied[x] = !IsBackground(At(x, y));
        }
        return occupied;
    }
}
