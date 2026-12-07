using System.Globalization;
using Microsoft.Win32;

namespace VsCodeTabs;

internal readonly record struct ThemeHints(
    Color TabHover,
    Color Card,
    Color CardBorder,
    Color CardText,
    int GlassOpacity,
    int HoverDelay,
    int TabGap,
    bool GlassAuto,
    int TitleBarHeight)
{
    const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static readonly ThemeHints Default = new(Color.Empty, Color.Empty, Color.Empty, Color.Empty, 100, 500, 4, false, 30);

    public int EffectiveGlass => GlassAuto && Registry.GetValue(PersonalizeKey, "EnableTransparency", 1) is 0 ? 100 : GlassOpacity;

    public string Format() => string.Join(' ',
        $"tabHover={FormatColor(TabHover)}",
        $"card={FormatColor(Card)}",
        $"cardBorder={FormatColor(CardBorder)}",
        $"cardText={FormatColor(CardText)}",
        $"glass={GlassOpacity}",
        $"glassAuto={(GlassAuto ? 1 : 0)}",
        $"delay={HoverDelay}",
        $"gap={TabGap}",
        $"titleBar={TitleBarHeight}");

    public static ThemeHints Parse(string fields)
    {
        var hints = Default;
        foreach (var field in fields.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = field.IndexOf('=');
            if (separator <= 0)
                continue;
            var value = field[(separator + 1)..];
            hints = field[..separator] switch
            {
                "tabHover" => hints with { TabHover = ParseColor(value) },
                "card" => hints with { Card = ParseColor(value) },
                "cardBorder" => hints with { CardBorder = ParseColor(value) },
                "cardText" => hints with { CardText = ParseColor(value) },
                "glass" when int.TryParse(value, out var glass) => hints with { GlassOpacity = Math.Clamp(glass, 0, 100) },
                "delay" when int.TryParse(value, out var delay) => hints with { HoverDelay = Math.Max(0, delay) },
                "gap" when int.TryParse(value, out var gap) => hints with { TabGap = Math.Clamp(gap, 0, 16) },
                "glassAuto" => hints with { GlassAuto = value == "1" },
                "titleBar" when int.TryParse(value, out var height) => hints with { TitleBarHeight = Math.Clamp(height, 20, 80) },
                _ => hints,
            };
        }
        return hints;
    }

    static string FormatColor(Color color) => color.IsEmpty ? "" : $"#{color.R:x2}{color.G:x2}{color.B:x2}{color.A:x2}";

    static Color ParseColor(string value)
    {
        var hex = value.TrimStart('#');
        if (hex.Length is 3 or 4)
            hex = string.Concat(hex.Select(digit => $"{digit}{digit}"));
        if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber, null, out var argb))
            return Color.Empty;
        return hex.Length == 6
            ? Color.FromArgb((int)(0xFF000000 | argb))
            : Color.FromArgb((int)((argb << 24) | (argb >> 8)));
    }
}
