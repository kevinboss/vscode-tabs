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
        for (var i = 0; i + 2 < title.Length; i++)
        {
            var boundary = i == 0 || !char.IsAsciiLetterOrDigit(title[i - 1]);
            if (
                boundary
                && char.IsAsciiLetter(title[i])
                && title[i + 1] == ':'
                && title[i + 2] is '\\' or '/'
            )
                return i;
            if (
                (i == 0 || title[i - 1] == ' ')
                && title[i] == '\\'
                && title[i + 1] == '\\'
                && title[i + 2] is not ('\\' or ' ')
            )
                return i;
        }
        return -1;
    }

    static List<string> Parts(string title) =>
        WithoutAppName(title.TrimStart('●', ' '))
            .Split(formats.Select(format => format.Separator).ToArray(), StringSplitOptions.None)
            .ToList();
}
