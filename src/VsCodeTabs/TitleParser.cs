namespace VsCodeTabs;

internal readonly record struct TabLabel(string Name, string Detail);

internal readonly record struct TitleFormat(string AppName, string Separator)
{
    public static readonly TitleFormat Default = new("Visual Studio Code", " - ");

    public string Suffix => Separator + AppName;
}

internal static class TitleParser
{
    static TitleFormat[] formats = [TitleFormat.Default];

    public static void UseFormats(IEnumerable<TitleFormat> reported)
    {
        var known = reported
            .Where(format => format.AppName.Length > 0 && format.Separator.Length > 0)
            .Distinct()
            .ToArray();
        formats = known.Length > 0 ? known : [TitleFormat.Default];
    }

    public static TabLabel Label(string title)
    {
        if (Folder(title) is { } path)
            return new TabLabel(
                Path.GetFileName(path),
                Path.GetFileName(Path.GetDirectoryName(path) ?? "")
            );
        var parts = Parts(title);
        return new TabLabel(parts.Count > 0 ? parts[^1] : title, "");
    }

    public static string Identity(string title)
    {
        if (Folder(title) is { } path)
            return path;
        var parts = Parts(title);
        return parts.Count > 0 ? parts[^1] : title;
    }

    public static string? Folder(string title)
    {
        var start = PathStart(title);
        if (start < 0)
            return null;
        var path = WithoutAppName(title[start..]).TrimEnd('\\', '/', ' ');
        return path.Length > 2 ? path : null;
    }

    static string WithoutAppName(string title)
    {
        foreach (var format in formats)
        {
            if (title.EndsWith(format.Suffix, StringComparison.Ordinal))
                return title[..^format.Suffix.Length];
        }
        return title;
    }

    static int PathStart(string title)
    {
        var paths = Enumerable.Range(0, title.Length).Where(i => IsPathStart(title, i)).ToList();
        // The editor's part of the title can hold a path too, for example for a local page in the browser.
        var parts = paths.Where(i => IsPartStart(title, i)).ToList();
        return parts.Count > 0 ? parts[^1]
            : paths.Count > 0 ? paths[0]
            : -1;
    }

    static bool IsPartStart(string title, int index) =>
        index == 0
        || formats.Any(format =>
            title[..index].EndsWith(format.Separator, StringComparison.Ordinal)
        );

    static bool IsPathStart(string title, int index)
    {
        if (index + 2 >= title.Length)
            return false;
        var drive =
            (index == 0 || !char.IsAsciiLetterOrDigit(title[index - 1]))
            && char.IsAsciiLetter(title[index])
            && title[index + 1] == ':'
            && title[index + 2] is '\\' or '/';
        var share =
            (index == 0 || title[index - 1] == ' ')
            && title[index] == '\\'
            && title[index + 1] == '\\'
            && title[index + 2] is not ('\\' or ' ');
        return drive || share;
    }

    static List<string> Parts(string title) =>
        WithoutAppName(title.TrimStart('●', ' '))
            .Split(formats.Select(format => format.Separator).ToArray(), StringSplitOptions.None)
            .ToList();
}
