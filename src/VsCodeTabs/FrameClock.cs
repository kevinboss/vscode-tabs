using System.Diagnostics;

namespace VsCodeTabs;

internal interface IAnimated
{
    void OnFrame();
}

internal static class FrameClock
{
    const uint WaitTimeoutMilliseconds = 100;
    const double MinFrameMilliseconds = 4;

    static readonly object Gate = new();
    static readonly HashSet<IAnimated> Subscribers = [];
    static SynchronizationContext? context;
    static Thread? thread;
    static int queued;
    static bool compositorClock = true;

    public static void Subscribe(IAnimated subscriber)
    {
        lock (Gate)
        {
            context ??= SynchronizationContext.Current;
            if (!Subscribers.Add(subscriber) || thread is not null || context is null)
                return;
            thread = new Thread(Run) { IsBackground = true, Name = "FrameClock" };
            thread.Start();
        }
    }

    public static void Unsubscribe(IAnimated subscriber)
    {
        lock (Gate)
            Subscribers.Remove(subscriber);
    }

    static void Run()
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            var started = watch.Elapsed.TotalMilliseconds;
            WaitForFrame();
            var waited = watch.Elapsed.TotalMilliseconds - started;
            if (waited < MinFrameMilliseconds)
                Thread.Sleep(TimeSpan.FromMilliseconds(MinFrameMilliseconds - waited));

            SynchronizationContext target;
            lock (Gate)
            {
                if (Subscribers.Count == 0)
                {
                    thread = null;
                    return;
                }
                target = context!;
            }
            if (Interlocked.Exchange(ref queued, 1) == 0)
                target.Post(_ => Tick(), null);
        }
    }

    static void Tick()
    {
        Volatile.Write(ref queued, 0);
        IAnimated[] targets;
        lock (Gate)
            targets = [.. Subscribers];
        foreach (var target in targets)
            target.OnFrame();
    }

    static void WaitForFrame()
    {
        if (compositorClock)
        {
            try
            {
                _ = Native.DCompositionWaitForCompositorClock(
                    0,
                    IntPtr.Zero,
                    WaitTimeoutMilliseconds
                );
                return;
            }
            catch (Exception exception)
                when (exception is EntryPointNotFoundException or DllNotFoundException)
            {
                compositorClock = false;
            }
        }
        if (Native.DwmFlush() != 0)
            Thread.Sleep(16);
    }
}
