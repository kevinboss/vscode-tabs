namespace VsCodeTabs;

/// <summary>
/// Tells when the extension has left every VS Code window, as it does when it is uninstalled or disabled.
/// A window that reloads disconnects only briefly, so the extension counts as gone only after a grace period.
/// </summary>
internal sealed class ExtensionWatch(int graceSeconds)
{
    bool seen;
    int absentSeconds;

    /// <summary>Called once a second. Returns true once no extension has been connected for the grace period, after one was.</summary>
    public bool Gone(bool connected)
    {
        if (connected)
        {
            seen = true;
            absentSeconds = 0;
            return false;
        }
        return seen && ++absentSeconds >= graceSeconds;
    }
}
