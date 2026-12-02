using System.Globalization;

namespace VsCodeTabs;

internal readonly record struct ThemeHints(
    Color TabHover,
    Color Card,
    Color CardBorder,
    Color CardText,
    int GlassOpacity,
    int HoverDelay)
{
    public static readonly ThemeHints Default = new(Color.Empty, Color.Empty, Color.Empty, Color.Empty, 100, 500);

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
                _ => hints,
            };
        }
        return hints;
    }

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
