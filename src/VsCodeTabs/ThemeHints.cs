using System.Globalization;
using Microsoft.Win32;

namespace VsCodeTabs;

internal readonly record struct ThemeHints(
    Color TitleBar,
    Color TabActive,
    Color TabActiveBorder,
    Color TabActiveText,
    Color TabInactiveText,
    Color TabHover,
    Color TabHoverText,
    Color Icon,
    Color IconHover,
    Color Card,
    Color CardBorder,
    Color CardText,
    int GlassOpacity,
    int HoverDelay,
    int TabGap,
    bool GlassAuto,
    int TitleBarHeight
)
{
    const string PersonalizeKey =
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    const int MaxTitleBarDistance = 3;

    public static readonly ThemeHints Default = new(
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        Color.Empty,
        100,
        500,
        4,
        false,
        30
    );

    public bool Matches(Color titleBar) =>
        TitleBar.IsEmpty
        || Math.Abs(TitleBar.R - titleBar.R)
            + Math.Abs(TitleBar.G - titleBar.G)
            + Math.Abs(TitleBar.B - titleBar.B)
            <= MaxTitleBarDistance;

    public ThemeHints WithoutColors() =>
        this with
        {
            TitleBar = Color.Empty,
            TabActive = Color.Empty,
            TabActiveBorder = Color.Empty,
            TabActiveText = Color.Empty,
            TabInactiveText = Color.Empty,
            TabHover = Color.Empty,
            TabHoverText = Color.Empty,
            Icon = Color.Empty,
            IconHover = Color.Empty,
            Card = Color.Empty,
            CardBorder = Color.Empty,
            CardText = Color.Empty,
        };

    public int EffectiveGlass =>
        GlassAuto && Registry.GetValue(PersonalizeKey, "EnableTransparency", 1) is 0
            ? 100
            : GlassOpacity;

    public string Format() =>
        string.Join(
            ' ',
            $"bar={FormatColor(TitleBar)}",
            $"tabActive={FormatColor(TabActive)}",
            $"tabActiveBorder={FormatColor(TabActiveBorder)}",
            $"tabActiveText={FormatColor(TabActiveText)}",
            $"tabInactiveText={FormatColor(TabInactiveText)}",
            $"tabHover={FormatColor(TabHover)}",
            $"tabHoverText={FormatColor(TabHoverText)}",
            $"icon={FormatColor(Icon)}",
            $"iconHover={FormatColor(IconHover)}",
            $"card={FormatColor(Card)}",
            $"cardBorder={FormatColor(CardBorder)}",
            $"cardText={FormatColor(CardText)}",
            $"glass={GlassOpacity}",
            $"glassAuto={(GlassAuto ? 1 : 0)}",
            $"delay={HoverDelay}",
            $"gap={TabGap}",
            $"titleBar={TitleBarHeight}"
        );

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
                "bar" => hints with { TitleBar = ParseColor(value) },
                "tabActive" => hints with { TabActive = ParseColor(value) },
                "tabActiveBorder" => hints with { TabActiveBorder = ParseColor(value) },
                "tabActiveText" => hints with { TabActiveText = ParseColor(value) },
                "tabInactiveText" => hints with { TabInactiveText = ParseColor(value) },
                "tabHover" => hints with { TabHover = ParseColor(value) },
                "tabHoverText" => hints with { TabHoverText = ParseColor(value) },
                "icon" => hints with { Icon = ParseColor(value) },
                "iconHover" => hints with { IconHover = ParseColor(value) },
                "card" => hints with { Card = ParseColor(value) },
                "cardBorder" => hints with { CardBorder = ParseColor(value) },
                "cardText" => hints with { CardText = ParseColor(value) },
                "glass" when int.TryParse(value, out var glass) => hints with
                {
                    GlassOpacity = Math.Clamp(glass, 0, 100),
                },
                "delay" when int.TryParse(value, out var delay) => hints with
                {
                    HoverDelay = Math.Max(0, delay),
                },
                "gap" when int.TryParse(value, out var gap) => hints with
                {
                    TabGap = Math.Clamp(gap, 0, 16),
                },
                "glassAuto" => hints with { GlassAuto = value == "1" },
                "titleBar" when int.TryParse(value, out var height) => hints with
                {
                    TitleBarHeight = Math.Clamp(height, 20, 80),
                },
                _ => hints,
            };
        }
        return hints;
    }

    static string FormatColor(Color color) =>
        color.IsEmpty ? "" : $"#{color.R:x2}{color.G:x2}{color.B:x2}{color.A:x2}";

    static Color ParseColor(string value)
    {
        var hex = value.TrimStart('#');
        if (hex.Length is 3 or 4)
            hex = string.Concat(hex.Select(digit => $"{digit}{digit}"));
        if (
            hex.Length is not (6 or 8)
            || !uint.TryParse(hex, NumberStyles.HexNumber, null, out var argb)
        )
            return Color.Empty;
        return hex.Length == 6
            ? Color.FromArgb((int)(0xFF000000 | argb))
            : Color.FromArgb((int)((argb << 24) | (argb >> 8)));
    }
}
