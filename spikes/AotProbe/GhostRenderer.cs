using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.Graphics.Gdi;

namespace AotProbe;

internal readonly record struct Rgb(byte R, byte G, byte B)
{
    public D2D1_COLOR_F ToColor() =>
        new()
        {
            r = R / 255f,
            g = G / 255f,
            b = B / 255f,
            a = 1f,
        };

    public static Rgb Blend(Rgb from, Rgb to, float amount) =>
        new(Mix(from.R, to.R, amount), Mix(from.G, to.G, amount), Mix(from.B, to.B, amount));

    static byte Mix(byte from, byte to, float amount) =>
        (byte)Math.Round(from + (to - from) * amount);
}

internal sealed record GhostStyle(Rgb Background, Rgb Border, Rgb Text)
{
    public static readonly GhostStyle DarkModern = new(
        new Rgb(0x18, 0x18, 0x18),
        new Rgb(0x2B, 0x2B, 0x2B),
        new Rgb(0xCC, 0xCC, 0xCC)
    );

    public Rgb Detail => Rgb.Blend(Background, Text, 0.7f);
}

internal sealed unsafe class GhostRenderer : IDisposable
{
    const string FontFamily = "Segoe UI";

    readonly IDWriteFactory* writeFactory;
    readonly ID2D1Factory* drawFactory;
    readonly Dictionary<float, nint> formats = [];
    ID2D1DCRenderTarget* target;

    public GhostRenderer()
    {
        var writeId = IDWriteFactory.IID_Guid;
        void* write;
        PInvoke
            .DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED, &writeId, &write)
            .ThrowOnFailure();
        writeFactory = (IDWriteFactory*)write;

        var drawId = ID2D1Factory.IID_Guid;
        void* draw;
        PInvoke
            .D2D1CreateFactory(
                D2D1_FACTORY_TYPE.D2D1_FACTORY_TYPE_SINGLE_THREADED,
                &drawId,
                null,
                &draw
            )
            .ThrowOnFailure();
        drawFactory = (ID2D1Factory*)draw;
    }

    public void Draw(
        HDC hdc,
        int width,
        int height,
        float scale,
        string name,
        string detail,
        GhostStyle style
    )
    {
        if (target is null)
            target = CreateTarget();
        target->BindDC(hdc, new RECT { right = width, bottom = height });
        target->BeginDraw();
        target->Clear(style.Background.ToColor());

        var radius = S(5, scale);
        var outline = new D2D1_ROUNDED_RECT
        {
            rect = new D2D_RECT_F
            {
                left = 0.5f,
                top = 0.5f,
                right = width - 1.5f,
                bottom = height - 1.5f,
            },
            radiusX = radius,
            radiusY = radius,
        };
        var fill = Brush(style.Background);
        var border = Brush(style.Border);
        target->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
        target->FillRoundedRectangle(outline, (ID2D1Brush*)fill);
        target->DrawRoundedRectangle(outline, (ID2D1Brush*)border, 1f, null);
        fill->Release();
        border->Release();

        var left = S(10, scale);
        var right = width - S(10, scale);
        var nameSize = 13f * scale;
        DrawText(name, nameSize, left, right, height, style.Text);
        if (detail.Length > 0)
        {
            var detailLeft = left + Width(name, nameSize) + S(6, scale);
            if (right - detailLeft > S(12, scale))
                DrawText(detail, 12f * scale, detailLeft, right, height, style.Detail);
        }

        if (target->EndDraw(null, null) == HRESULT.D2DERR_RECREATE_TARGET)
        {
            target->Release();
            target = null;
        }
    }

    public void Dispose()
    {
        if (target is not null)
            target->Release();
        foreach (var format in formats.Values)
            ((IDWriteTextFormat*)format)->Release();
        drawFactory->Release();
        writeFactory->Release();
    }

    ID2D1SolidColorBrush* Brush(Rgb color)
    {
        ID2D1SolidColorBrush* brush;
        target->CreateSolidColorBrush(color.ToColor(), null, &brush);
        return brush;
    }

    void DrawText(string text, float size, int left, int right, int height, Rgb color)
    {
        if (right <= left || text.Length == 0)
            return;
        var layout = Layout(text, size, right - left, height);
        var brush = Brush(color);
        target->DrawTextLayout(
            new D2D_POINT_2F { x = left, y = 0 },
            layout,
            (ID2D1Brush*)brush,
            D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP
        );
        brush->Release();
        layout->Release();
    }

    int Width(string text, float size)
    {
        var layout = Layout(text, size, float.MaxValue, float.MaxValue);
        layout->GetMetrics(out DWRITE_TEXT_METRICS metrics);
        layout->Release();
        return (int)Math.Ceiling(metrics.widthIncludingTrailingWhitespace);
    }

    IDWriteTextLayout* Layout(string text, float size, float maxWidth, float maxHeight)
    {
        IDWriteTextLayout* layout;
        writeFactory->CreateTextLayout(
            text,
            (uint)text.Length,
            Format(size),
            maxWidth,
            maxHeight,
            &layout
        );
        return layout;
    }

    IDWriteTextFormat* Format(float size)
    {
        if (formats.TryGetValue(size, out var cached))
            return (IDWriteTextFormat*)cached;
        IDWriteTextFormat* format;
        writeFactory->CreateTextFormat(
            FontFamily,
            null,
            DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
            DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL,
            DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL,
            size,
            "",
            &format
        );
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        format->SetTextAlignment(DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING);
        IDWriteInlineObject* ellipsis;
        writeFactory->CreateEllipsisTrimmingSign(format, &ellipsis);
        format->SetTrimming(
            new DWRITE_TRIMMING
            {
                granularity = DWRITE_TRIMMING_GRANULARITY.DWRITE_TRIMMING_GRANULARITY_CHARACTER,
            },
            ellipsis
        );
        ellipsis->Release();
        formats[size] = (nint)format;
        return format;
    }

    ID2D1DCRenderTarget* CreateTarget()
    {
        var properties = new D2D1_RENDER_TARGET_PROPERTIES
        {
            type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
            pixelFormat = new D2D1_PIXEL_FORMAT
            {
                format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE,
            },
            dpiX = 96f,
            dpiY = 96f,
            usage = D2D1_RENDER_TARGET_USAGE.D2D1_RENDER_TARGET_USAGE_GDI_COMPATIBLE,
            minLevel = D2D1_FEATURE_LEVEL.D2D1_FEATURE_LEVEL_DEFAULT,
        };
        ID2D1DCRenderTarget* created;
        drawFactory->CreateDCRenderTarget(properties, &created);
        created->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_CLEARTYPE);
        return created;
    }

    static int S(int value, float scale) => (int)Math.Round(value * scale);
}
