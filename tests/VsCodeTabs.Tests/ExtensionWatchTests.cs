namespace VsCodeTabs.Tests;

public sealed class ExtensionWatchTests
{
    [Fact]
    public void A_helper_no_extension_ever_reached_stays()
    {
        var watch = new ExtensionWatch(graceSeconds: 3);

        Assert.All(Enumerable.Range(0, 10), _ => Assert.False(watch.Gone(connected: false)));
    }

    [Fact]
    public void The_extension_counts_as_gone_after_the_grace_period()
    {
        var watch = new ExtensionWatch(graceSeconds: 3);
        watch.Gone(connected: true);

        Assert.False(watch.Gone(connected: false));
        Assert.False(watch.Gone(connected: false));
        Assert.True(watch.Gone(connected: false));
    }

    [Fact]
    public void A_reconnect_within_the_grace_period_starts_the_count_again()
    {
        var watch = new ExtensionWatch(graceSeconds: 3);
        watch.Gone(connected: true);
        watch.Gone(connected: false);
        watch.Gone(connected: false);

        Assert.False(watch.Gone(connected: true));
        Assert.False(watch.Gone(connected: false));
        Assert.False(watch.Gone(connected: false));
        Assert.True(watch.Gone(connected: false));
    }
}
