using System.Drawing.Imaging;
using System.Globalization;
using VsCodeTabs;

string Value(string flag, string fallback)
{
    var index = Array.IndexOf(args, flag);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
}

var scale = float.Parse(Value("--scale", "1"), CultureInfo.InvariantCulture);
var size = new Size(
    (int)Math.Round(int.Parse(Value("--width", "180"), CultureInfo.InvariantCulture) * scale),
    (int)Math.Round(int.Parse(Value("--height", "28"), CultureInfo.InvariantCulture) * scale)
);
var palette = default(Palette) with
{
    Background = Color.FromArgb(0x18, 0x18, 0x18),
    ActiveBorder = Color.FromArgb(0x2B, 0x2B, 0x2B),
    ActiveText = Color.FromArgb(0xCC, 0xCC, 0xCC),
};
var label = new TabLabel(Value("--name", "billing-api"), Value("--detail", "feature/TAX-413"));

using var ghost = new TabGhost(label, palette, scale, size);
using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
ghost.DrawToBitmap(bitmap, new Rectangle(Point.Empty, size));
bitmap.Save(Value("--snapshot", "ghost-reference.png"), ImageFormat.Png);
