namespace VsCodeTabs.Tests;

public sealed class StateTests : IDisposable
{
    readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "vscode-tabs-tests",
        Guid.NewGuid().ToString("N")
    );

    const string Executable = @"D:\VS Code\Code.exe";

    string StatePath => Path.Combine(folder, "state.json");

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void Tab_order_survives_a_restart()
    {
        using (var first = new TabManager(folder))
            first.SaveOrder([@"D:\acme\storefront", @"D:\acme\docs"]);

        using var second = new TabManager(folder);
        second.LoadState();

        Assert.Equal(0, second.Rank(@"D:\acme\storefront"));
        Assert.Equal(1, second.Rank(@"D:\acme\docs"));
    }

    [Fact]
    public void An_installation_has_no_tabs_until_its_settings_are_in_place()
    {
        using (var first = new TabManager(folder))
        {
            first.LoadState();
            Assert.False(first.HasTabs(Executable));
            first.SetHostReady("window", Executable, false);
            Assert.False(first.HasTabs(Executable));
            first.SetHostReady("window", Executable, true);
            Assert.True(first.HasTabs(Executable));
        }

        using var second = new TabManager(folder);
        second.LoadState();

        Assert.True(second.HasTabs(Executable));
        Assert.False(second.HasTabs(@"D:\portable\Code.exe"));
    }

    [Fact]
    public void An_installation_loses_its_tabs_when_no_window_has_the_settings()
    {
        using (var first = new TabManager(folder))
        {
            first.SetHostReady("default profile", Executable, true);
            first.SetHostReady("other profile", Executable, false);
            Assert.True(first.HasTabs(Executable));
            first.SetHostReady("default profile", Executable, false);
            Assert.False(first.HasTabs(Executable));
        }

        using var second = new TabManager(folder);
        second.LoadState();

        Assert.False(second.HasTabs(Executable));
    }

    [Fact]
    public void State_saved_before_readiness_was_tracked_keeps_the_tabs()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            StatePath,
            """{ "order": [], "themeHints": { "D:\\VS Code\\Code.exe": "gap=4" } }"""
        );

        using var manager = new TabManager(folder);
        manager.LoadState();

        Assert.True(manager.HasTabs(Executable));
    }

    [Fact]
    public void A_corrupt_state_file_starts_empty()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(StatePath, "{ not json");

        using var manager = new TabManager(folder);
        manager.LoadState();

        Assert.Equal(int.MaxValue, manager.Rank(@"D:\acme\docs"));
    }

    [Fact]
    public void A_locked_state_file_does_not_stop_the_app()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(StatePath, "{}");
        using var manager = new TabManager(folder);

        using (new FileStream(StatePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(Record.Exception(() => manager.SaveOrder([@"D:\acme\billing-api"])));
    }
}
