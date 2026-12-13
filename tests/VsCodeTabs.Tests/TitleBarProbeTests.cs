namespace VsCodeTabs.Tests;

public sealed class TitleBarProbeTests
{
    static readonly Func<int, int> Unscaled = value => value;

    [Theory]
    [InlineData("title-bar-level4.png", 62)]
    [InlineData("title-bar-level6.png", 90)]
    public void Reads_the_title_bar_height_from_the_close_button(string fixture, int height)
    {
        var image = TitleBarImage.Load(fixture);

        Assert.Equal(
            height,
            TitleBarProbe.CaptionHeight(
                image.At,
                image.Width,
                image.Height,
                0,
                Unscaled,
                image.IsBackground
            )
        );
    }

    [Theory]
    [InlineData("title-bar-level4.png", 62, -1, 854, true)]
    [InlineData("title-bar-level4.png", 62, 1013, 1015, false)]
    [InlineData("title-bar-level4.png", 62, 933, 962, false)]
    [InlineData("title-bar-level4.png", 62, 880, 908, false)]
    [InlineData("title-bar-level4.png", 62, 826, 854, false)]
    [InlineData("title-bar-level4.png", 62, 772, 854, true)]
    [InlineData("title-bar-level4.png", 62, 846, 854, false)]
    [InlineData("title-bar-level6.png", 90, -1, 764, true)]
    [InlineData("title-bar-level6.png", 90, 950, 997, false)]
    [InlineData("title-bar-level6.png", 90, 722, 764, false)]
    [InlineData("title-bar-level6.png", 90, 644, 764, true)]
    [InlineData("title-bar-level6.png", 90, 756, 764, false)]
    public void Stops_at_the_title_text_and_finds_partly_covered_buttons(
        string fixture,
        int barHeight,
        int stripEdge,
        int start,
        bool textSeen
    )
    {
        var image = TitleBarImage.Load(fixture);

        var found = TitleBarProbe.ButtonsStart(
            image.Occupied(barHeight, stripEdge),
            image.Width,
            barHeight,
            stripEdge,
            Unscaled
        );

        Assert.Equal((start, textSeen), found);
    }

    [Theory]
    [InlineData("title-bar-level4.png", 62, 920)]
    [InlineData("title-bar-level4.png", 62, 860)]
    [InlineData("title-bar-level6.png", 90, 930)]
    [InlineData("title-bar-level6.png", 90, 780)]
    public void A_partly_covered_icon_is_not_taken_for_text(
        string fixture,
        int barHeight,
        int stripEdge
    )
    {
        var image = TitleBarImage.Load(fixture);

        var found = TitleBarProbe.ButtonsStart(
            image.Occupied(barHeight, stripEdge),
            image.Width,
            barHeight,
            stripEdge,
            Unscaled
        );

        Assert.False(found.TextSeen);
    }
}
