using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.Graphics.Imaging;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal readonly record struct GradientStop(float Position, Color Color);

internal sealed unsafe class Canvas(bool transparent) : IDisposable
{
    readonly Dictionary<(string Path, int Size), nint> icons = [];
    ID2D1DCRenderTarget* target;
    ID2D1SolidColorBrush* brush;

    float offset = 0.5f;

    public bool Transparent => transparent;

    public bool HighQualityPixelOffset
    {
        set => offset = value ? 0f : 0.5f;
    }

    public ID2D1RenderTarget* Target => (ID2D1RenderTarget*)target;

    public void Begin(HDC hdc, Size size)
    {
        if (target is null)
            Create();
        target->BindDC(hdc, new RECT { right = size.Width, bottom = size.Height });
        target->BeginDraw();
        target->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
    }

    public void End()
    {
        if (target->EndDraw(null, null) == HRESULT.D2DERR_RECREATE_TARGET)
            Reset();
    }

    public void Clear(Color color)
    {
        var value = ToColor(color);
        target->Clear(&value);
    }

    public ID2D1Brush* Brush(Color color)
    {
        var value = ToColor(color);
        brush->SetColor(&value);
        return (ID2D1Brush*)brush;
    }

    public void FillRectangle(RectangleF rect, Color color)
    {
        target->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
        var bounds = ToRect(rect);
        target->FillRectangle(&bounds, Brush(color));
        target->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
    }

    public void FillRoundedRectangle(RectangleF rect, float radius, Color color)
    {
        var shape = Rounded(rect, radius);
        target->FillRoundedRectangle(&shape, Brush(color));
    }

    public void DrawRoundedRectangle(RectangleF rect, float radius, Color color, float width)
    {
        var shape = Rounded(rect, radius);
        target->DrawRoundedRectangle(&shape, Brush(color), width, null);
    }

    public void FillGradient(
        RectangleF rect,
        float radius,
        float startX,
        float endX,
        ReadOnlySpan<GradientStop> stops
    )
    {
        var native = stackalloc D2D1_GRADIENT_STOP[stops.Length];
        for (var i = 0; i < stops.Length; i++)
            native[i] = new D2D1_GRADIENT_STOP
            {
                position = stops[i].Position,
                color = ToColor(stops[i].Color),
            };
        ID2D1GradientStopCollection* collection = null;
        ID2D1LinearGradientBrush* gradient = null;
        try
        {
            target->CreateGradientStopCollection(
                native,
                (uint)stops.Length,
                D2D1_GAMMA.D2D1_GAMMA_2_2,
                D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP,
                &collection
            );
            var properties = new D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES
            {
                startPoint = new D2D_POINT_2F { x = startX + offset, y = rect.Top + offset },
                endPoint = new D2D_POINT_2F { x = endX + offset, y = rect.Top + offset },
            };
            target->CreateLinearGradientBrush(&properties, null, collection, &gradient);
            var shape = Rounded(rect, radius);
            target->FillRoundedRectangle(&shape, (ID2D1Brush*)gradient);
        }
        finally
        {
            if (gradient is not null)
                gradient->Release();
            if (collection is not null)
                collection->Release();
        }
    }

    public void DrawLine(PointF from, PointF to, Color color, float width)
    {
        target->DrawLine(
            new D2D_POINT_2F { x = from.X + offset, y = from.Y + offset },
            new D2D_POINT_2F { x = to.X + offset, y = to.Y + offset },
            Brush(color),
            width,
            null
        );
    }

    public void FillPolygon(ReadOnlySpan<PointF> points, Color color)
    {
        if (points.Length < 3)
            return;
        ID2D1PathGeometry* path = null;
        ID2D1GeometrySink* sink = null;
        try
        {
            Direct2D.Factory->CreatePathGeometry(&path);
            path->Open(&sink);
            sink->SetFillMode(D2D1_FILL_MODE.D2D1_FILL_MODE_WINDING);
            sink->BeginFigure(
                new D2D_POINT_2F { x = points[0].X + offset, y = points[0].Y + offset },
                D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_FILLED
            );
            var rest = stackalloc D2D_POINT_2F[points.Length - 1];
            for (var i = 1; i < points.Length; i++)
                rest[i - 1] = new D2D_POINT_2F
                {
                    x = points[i].X + offset,
                    y = points[i].Y + offset,
                };
            sink->AddLines(rest, (uint)(points.Length - 1));
            sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_CLOSED);
            sink->Close();
            target->FillGeometry((ID2D1Geometry*)path, Brush(color), null);
        }
        finally
        {
            if (sink is not null)
                sink->Release();
            if (path is not null)
                path->Release();
        }
    }

    public void DrawText(IReadOnlyList<TextRun> runs) => LabelText.Draw(this, runs);

    public bool DrawIcon(string path, int x, int y, int size)
    {
        var bitmap = Icon(path, size);
        if (bitmap is null)
            return false;
        var destination = new D2D_RECT_F
        {
            left = x,
            top = y,
            right = x + size,
            bottom = y + size,
        };
        target->DrawBitmap(
            bitmap,
            &destination,
            1f,
            D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_LINEAR,
            null
        );
        return true;
    }

    public void Dispose() => Reset();

    ID2D1Bitmap* Icon(string path, int size)
    {
        if (icons.TryGetValue((path, size), out var cached))
            return (ID2D1Bitmap*)cached;
        ID2D1Bitmap* bitmap = null;
        HICON icon = default;
        IWICBitmap* source = null;
        IWICFormatConverter* converter = null;
        try
        {
            fixed (char* file = path)
                if (
                    PInvoke.PrivateExtractIcons(file, 0, size, size, &icon, null, 1, 0) != 1
                    || icon == default
                )
                    return null;
            var imaging = Direct2D.Imaging;
            imaging->CreateBitmapFromHICON(icon, &source);
            imaging->CreateFormatConverter(&converter);
            var format = PInvoke.GUID_WICPixelFormat32bppPBGRA;
            converter->Initialize(
                (IWICBitmapSource*)source,
                &format,
                WICBitmapDitherType.WICBitmapDitherTypeNone,
                null,
                0,
                WICBitmapPaletteType.WICBitmapPaletteTypeCustom
            );
            target->CreateBitmapFromWicBitmap((IWICBitmapSource*)converter, null, &bitmap);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            bitmap = null;
        }
        finally
        {
            if (converter is not null)
                converter->Release();
            if (source is not null)
                source->Release();
            if (icon != default)
                _ = PInvoke.DestroyIcon(icon);
        }
        icons[(path, size)] = (nint)bitmap;
        return bitmap;
    }

    void Create()
    {
        var properties = new D2D1_RENDER_TARGET_PROPERTIES
        {
            // On the graphics card, EndDraw waits for the copy back into the DC behind everything else queued there,
            // which is up to 400 ms while VS Code renders new windows. A strip this small costs little to draw on the CPU.
            type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_SOFTWARE,
            pixelFormat = new D2D1_PIXEL_FORMAT
            {
                format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                alphaMode = transparent
                    ? D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED
                    : D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE,
            },
            dpiX = 96f,
            dpiY = 96f,
            usage = D2D1_RENDER_TARGET_USAGE.D2D1_RENDER_TARGET_USAGE_GDI_COMPATIBLE,
            minLevel = D2D1_FEATURE_LEVEL.D2D1_FEATURE_LEVEL_DEFAULT,
        };
        ID2D1DCRenderTarget* created;
        Direct2D.Factory->CreateDCRenderTarget(&properties, &created);
        created->SetTextAntialiasMode(
            transparent
                ? D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE
                : D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_CLEARTYPE
        );
        var black = new D2D1_COLOR_F { a = 1f };
        ID2D1SolidColorBrush* solid;
        created->CreateSolidColorBrush(&black, null, &solid);
        target = created;
        brush = solid;
    }

    void Reset()
    {
        foreach (var bitmap in icons.Values)
            if (bitmap != 0)
                ((ID2D1Bitmap*)bitmap)->Release();
        icons.Clear();
        if (brush is not null)
            brush->Release();
        if (target is not null)
            target->Release();
        brush = null;
        target = null;
    }

    D2D1_ROUNDED_RECT Rounded(RectangleF rect, float radius)
    {
        var clamped = Math.Max(0, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2));
        return new D2D1_ROUNDED_RECT
        {
            rect = ToRect(
                new RectangleF(rect.X + offset, rect.Y + offset, rect.Width, rect.Height)
            ),
            radiusX = clamped,
            radiusY = clamped,
        };
    }

    static D2D_RECT_F ToRect(RectangleF rect) =>
        new()
        {
            left = rect.Left,
            top = rect.Top,
            right = rect.Right,
            bottom = rect.Bottom,
        };

    public static D2D1_COLOR_F ToColor(Color color) =>
        new()
        {
            r = color.R / 255f,
            g = color.G / 255f,
            b = color.B / 255f,
            a = color.A / 255f,
        };
}
