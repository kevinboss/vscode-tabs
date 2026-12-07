namespace VsCodeTabs.Tests;

public sealed class ThemeHintsTests
{
    [Theory]
    [InlineData("delay=300 glass=80 glassAuto=1 gap=14 titleBar=35 tabHover=#2a2d2e card=#252526 cardBorder=#cccccc33 cardText=#cccccc")]
    [InlineData("delay= glass=100 glassAuto=0 gap=0")]
    [InlineData("glass=70 tabHover=#ffffff1a")]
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
