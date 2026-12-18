using System.Diagnostics;
using Windows.Win32;

namespace VsCodeTabs;

internal interface IAnimated
{
    void OnFrame();
}

internal static unsafe class FrameClock
{
    // The compositor clock stops while nothing on screen changes, such as right before an animation's first frame.
    const uint WaitTimeoutMilliseconds = 16;
    const double MinFrameMilliseconds = 4;

    static readonly object Gate = new();
    static readonly HashSet<IAnimated> Subscribers = [];
    static SynchronizationContext? context;
    static Thread? thread;
    static int queued;
    static bool compositorClock = true;

    /// <summary>Milliseconds on the high-resolution clock, which unlike <see cref="Environment.TickCount64"/> advances between frames.</summary>
    public static long Now => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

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
                _ = PInvoke.DCompositionWaitForCompositorClock(0, null, WaitTimeoutMilliseconds);
                return;
            }
            catch (Exception exception)
                when (exception is EntryPointNotFoundException or DllNotFoundException)
            {
                compositorClock = false;
            }
        }
        if (PInvoke.DwmFlush().Failed)
            Thread.Sleep(16);
    }
}
