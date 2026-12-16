namespace VsCodeTabs.Tests;

public sealed class TitleParserTests : IDisposable
{
    public TitleParserTests() => TitleParser.UseFormats([]);

    public void Dispose() => TitleParser.UseFormats([]);

    [Theory]
    [InlineData(
        @"package.json - D:\demo\acme\storefront",
        @"D:\demo\acme\storefront",
        "storefront",
        "acme"
    )]
    [InlineData(
        @"● package.json - D:\demo\acme\storefront",
        @"D:\demo\acme\storefront",
        "storefront",
        "acme"
    )]
    [InlineData(@"D:\demo\acme\storefront", @"D:\demo\acme\storefront", "storefront", "acme")]
    [InlineData(@"notes.md - D:\Work - Old\repo", @"D:\Work - Old\repo", "repo", "Work - Old")]
    [InlineData(
        @"notes.md - D:\demo\acme\docs - Visual Studio Code",
        @"D:\demo\acme\docs",
        "docs",
        "acme"
    )]
    [InlineData(@"main.ts - \\server\share\project", @"\\server\share\project", "project", "")]
    [InlineData(
        @"acme.code-workspace - D:\demo\acme.code-workspace",
        @"D:\demo\acme.code-workspace",
        "acme.code-workspace",
        "demo"
    )]
    [InlineData(
        @"Report (/D:/demo/acme/docs/report.html) - D:\demo\acme\docs",
        @"D:\demo\acme\docs",
        "docs",
        "acme"
    )]
    [InlineData(
        @"D:/demo/acme/docs/report.html - D:\demo\acme\docs",
        @"D:\demo\acme\docs",
        "docs",
        "acme"
    )]
    [InlineData(@"notes.md [D:\demo\acme\docs", @"D:\demo\acme\docs", "docs", "acme")]
    public void Takes_the_folder_from_the_path_that_forms_a_title_part(
        string title,
        string folder,
        string name,
        string detail
    )
    {
        Assert.Equal(folder, TitleParser.Folder(title));
        Assert.Equal(folder, TitleParser.Identity(title));
        Assert.Equal(new TabLabel(name, detail), TitleParser.Label(title));
    }

    [Theory]
    [InlineData("Welcome - Visual Studio Code", "Welcome")]
    [InlineData("Visual Studio Code", "Visual Studio Code")]
    [InlineData("readme.txt - Untitled (Workspace)", "Untitled (Workspace)")]
    public void Labels_a_window_without_folder_by_its_last_title_part(string title, string name)
    {
        Assert.Null(TitleParser.Folder(title));
        Assert.Equal(new TabLabel(name, ""), TitleParser.Label(title));
    }

    [Fact]
    public void Uses_the_separator_the_extension_reports()
    {
        TitleParser.UseFormats([new TitleFormat("Visual Studio Code", " | ")]);

        Assert.Equal(
            @"D:\demo\acme\docs",
            TitleParser.Folder(@"notes.md | D:\demo\acme\docs | Visual Studio Code")
        );
        Assert.Equal(@"D:\Work - Old\repo", TitleParser.Folder(@"notes.md | D:\Work - Old\repo"));
        Assert.Equal(
            new TabLabel("Welcome", ""),
            TitleParser.Label("Welcome | Visual Studio Code")
        );
    }

    [Fact]
    public void Falls_back_to_the_default_separator_when_no_host_reports_one()
    {
        TitleParser.UseFormats([new TitleFormat("Visual Studio Code", " | ")]);
        TitleParser.UseFormats([]);

        Assert.Equal(
            @"D:\demo\acme\docs",
            TitleParser.Folder(@"notes.md - D:\demo\acme\docs - Visual Studio Code")
        );
    }
}
