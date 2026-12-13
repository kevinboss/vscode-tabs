namespace VsCodeTabs.Tests;

public sealed class ThemeHintsTests
{
    [Theory]
    [InlineData(
        "delay=300 glass=80 glassAuto=1 gap=14 titleBar=35 tabHover=#2a2d2e card=#252526 cardBorder=#cccccc33 cardText=#cccccc"
    )]
    [InlineData("delay= glass=100 glassAuto=0 gap=0")]
    [InlineData("glass=70 tabHover=#ffffff1a")]
    [InlineData(
        "bar=#181c27 tabActive=#37373dtabActiveBorder=#f38518 tabActiveText=#cccccc tabInactiveText=#e7e7e799 tabHoverText=#ccc icon=#c5c5c5 iconHover=#5a5d5e50"
    )]
    public void Format_parses_back_to_the_same_hints(string line)
    {
        var hints = ThemeHints.Parse(line);

        Assert.Equal(hints, ThemeHints.Parse(hints.Format()));
    }

    [Fact]
    public void Missing_fields_keep_their_defaults()
    {
        Assert.Equal(ThemeHints.Default, ThemeHints.Parse(""));
    }

    [Theory]
    [InlineData("bar=#181c27", 0x18, 0x1c, 0x27, true)]
    [InlineData("bar=#181c27", 0x19, 0x1c, 0x28, true)]
    [InlineData("bar=#181c27", 0x18, 0x18, 0x18, false)]
    [InlineData("bar=#181c27", 0x10, 0x19, 0x2c, false)]
    [InlineData("bar=#181c27", 0x19, 0x1a, 0x1b, false)]
    [InlineData("bar=#181c27", 0xdd, 0xdd, 0xdd, false)]
    [InlineData("tabActive=#473241", 0xdd, 0xdd, 0xdd, true)]
    public void Hints_match_only_the_title_bar_of_their_theme(
        string line,
        int r,
        int g,
        int b,
        bool matches
    )
    {
        Assert.Equal(matches, ThemeHints.Parse(line).Matches(Color.FromArgb(r, g, b)));
    }

    [Fact]
    public void Without_colors_keeps_everything_but_the_colors()
    {
        var hints = ThemeHints.Parse(
            "bar=#181c27 tabActive=#473241 icon=#ffcff1 card=#252526 glass=80 delay=300 gap=14 titleBar=35"
        );

        Assert.Equal(
            ThemeHints.Parse("glass=80 delay=300 gap=14 titleBar=35"),
            hints.WithoutColors()
        );
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        var hints = ThemeHints.Parse("glass=500 gap=99 titleBar=5 delay=-3");

        Assert.Equal(100, hints.GlassOpacity);
        Assert.Equal(16, hints.TabGap);
        Assert.Equal(20, hints.TitleBarHeight);
        Assert.Equal(0, hints.HoverDelay);
    }
}
