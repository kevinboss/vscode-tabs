using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace VsCodeTabs;

internal sealed unsafe class Transitions : IDisposable
{
    readonly Dictionary<HWND, long> quietUntil = [];
    readonly UiTimer timer = new() { Interval = 50 };

    public Transitions() => timer.Tick += (_, _) => Restore(all: false);

    public void Hold(HWND hwnd, int milliseconds) =>
        Quiet(
            hwnd,
            Math.Max(Environment.TickCount64 + milliseconds, quietUntil.GetValueOrDefault(hwnd))
        );

    public void ReleaseAfter(HWND hwnd, int milliseconds) =>
        Quiet(hwnd, Environment.TickCount64 + milliseconds);

    public static void Enable(HWND hwnd) => Set(hwnd, enabled: true);

    public void Dispose()
    {
        Restore(all: true);
        timer.Dispose();
    }

    void Quiet(HWND hwnd, long until)
    {
        Set(hwnd, enabled: false);
        quietUntil[hwnd] = until;
        timer.Start();
    }

    void Restore(bool all)
    {
        var now = Environment.TickCount64;
        foreach (
            var hwnd in quietUntil
                .Where(entry => all || entry.Value <= now)
                .Select(entry => entry.Key)
                .ToList()
        )
        {
            quietUntil.Remove(hwnd);
            if (PInvoke.IsWindow(hwnd))
                Set(hwnd, enabled: true);
        }
        if (quietUntil.Count == 0)
            timer.Stop();
    }

    static void Set(HWND hwnd, bool enabled)
    {
        var disabled = enabled ? 0 : 1;
        _ = PInvoke.DwmSetWindowAttribute(
            hwnd,
            DWMWINDOWATTRIBUTE.DWMWA_TRANSITIONS_FORCEDISABLED,
            &disabled,
            sizeof(int)
        );
    }
}
