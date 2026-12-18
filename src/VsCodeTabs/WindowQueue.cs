using System.Collections.Concurrent;

namespace VsCodeTabs;

/// <summary>
/// Runs calls on VS Code's windows on a thread of its own, one after another in the order they were queued.
/// Each call waits until VS Code handles it, which is slow while VS Code builds a new window, and the tab strip must keep animating meanwhile.
/// </summary>
internal sealed class WindowQueue : IDisposable
{
    const int DrainTimeoutMilliseconds = 2000;

    readonly BlockingCollection<Action> work = [];
    readonly Thread thread;

    public WindowQueue()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "Windows" };
        thread.Start();
    }

    public void Enqueue(Action action)
    {
        if (!work.IsAddingCompleted)
            work.Add(action);
    }

    /// <summary>Runs <paramref name="after"/> on the calling thread once everything queued so far is done.</summary>
    public void Then(Action after)
    {
        var context = SynchronizationContext.Current;
        if (context is null)
        {
            after();
            return;
        }
        Enqueue(() => context.Post(_ => after(), null));
    }

    public void Dispose()
    {
        work.CompleteAdding();
        if (Thread.CurrentThread != thread)
            thread.Join(DrainTimeoutMilliseconds);
    }

    void Run()
    {
        foreach (var action in work.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                UiThread.Post(_ => UiThread.Fail(exception), null);
            }
        }
    }
}
