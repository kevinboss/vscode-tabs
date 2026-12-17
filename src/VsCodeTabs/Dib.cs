using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.Storage.Xps;

namespace VsCodeTabs;

internal sealed unsafe class Dib : IDisposable
{
    readonly HBITMAP bitmap;
    readonly HGDIOBJ previous;
    readonly uint* bits;
    bool disposed;

    public Dib(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        var info = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = Width,
                biHeight = -Height,
                biPlanes = 1,
                biBitCount = 32,
            },
        };
        Dc = PInvoke.CreateCompatibleDC(default);
        void* pixels;
        bitmap = PInvoke.CreateDIBSection(Dc, &info, DIB_USAGE.DIB_RGB_COLORS, &pixels, default, 0);
        if (bitmap == default)
        {
            var error = Marshal.GetLastPInvokeError();
            _ = PInvoke.DeleteDC(Dc);
            throw new Win32Exception(error);
        }
        bits = (uint*)pixels;
        previous = PInvoke.SelectObject(Dc, bitmap);
    }

    public int Width { get; }

    public int Height { get; }

    public HDC Dc { get; }

    public Span<uint> Pixels
    {
        get
        {
            _ = PInvoke.GdiFlush();
            return new Span<uint>(bits, Width * Height);
        }
    }

    public Span<uint> Row(int y) => Pixels.Slice(y * Width, Width);

    public void CopyFromScreen(int x, int y)
    {
        var screen = PInvoke.GetDC(default);
        try
        {
            _ = PInvoke.BitBlt(Dc, 0, 0, Width, Height, screen, x, y, ROP_CODE.SRCCOPY);
        }
        finally
        {
            _ = PInvoke.ReleaseDC(default, screen);
        }
    }

    public bool PrintWindow(HWND hwnd) =>
        PInvoke.PrintWindow(hwnd, Dc, (PRINT_WINDOW_FLAGS)PInvoke.PW_RENDERFULLCONTENT);

    public void MakeOpaque()
    {
        foreach (ref var pixel in Pixels)
            pixel |= 0xFF000000;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        _ = PInvoke.SelectObject(Dc, previous);
        _ = PInvoke.DeleteObject(bitmap);
        _ = PInvoke.DeleteDC(Dc);
    }
}
