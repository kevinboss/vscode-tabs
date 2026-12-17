using Windows.Win32;

namespace VsCodeTabs;

internal sealed unsafe class UiTimer : IDisposable
{
    static readonly Dictionary<nuint, UiTimer> Running = [];
    static nuint nextId = 1;

    readonly nuint id = nextId++;
    int interval = 100;
    bool enabled;

    public event EventHandler? Tick;

    public int Interval
    {
        get => interval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            interval = value;
            if (enabled)
                _ = PInvoke.SetTimer(UiThread.Sink, id, (uint)interval, null);
        }
    }

    public bool Enabled
    {
        get => enabled;
        set
        {
            if (value)
                Start();
            else
                Stop();
        }
    }

    public void Start()
    {
        if (enabled)
            return;
        _ = PInvoke.SetTimer(UiThread.Sink, id, (uint)interval, null);
        Running[id] = this;
        enabled = true;
    }

    public void Stop()
    {
        if (!enabled)
            return;
        _ = PInvoke.KillTimer(UiThread.Sink, id);
        Running.Remove(id);
        enabled = false;
    }

    public void Dispose()
    {
        Stop();
        Tick = null;
    }

    internal static void Fire(nuint id)
    {
        if (Running.TryGetValue(id, out var timer))
            timer.Tick?.Invoke(timer, EventArgs.Empty);
    }
}
