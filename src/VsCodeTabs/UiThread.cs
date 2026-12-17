using System.Collections.Concurrent;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal static unsafe class UiThread
{
    const uint PostedWork = PInvoke.WM_APP + 1;

    static readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> Work = new();
    static SinkWindow? sink;
    static HWND sinkHandle;
    static uint threadId;
    static int workPosted;
    static Action<Exception>? failure;

    public static HWND Sink
    {
        get
        {
            if (sink is null)
                Install(failure ?? (exception => throw exception));
            return sinkHandle;
        }
    }

    public static bool IsCurrent => PInvoke.GetCurrentThreadId() == threadId;

    public static void Install(Action<Exception> onFailure)
    {
        failure = onFailure;
        if (sink is not null)
            return;
        threadId = PInvoke.GetCurrentThreadId();
        sink = new SinkWindow();
        sinkHandle = sink.Handle;
        SynchronizationContext.SetSynchronizationContext(new UiContext());
    }

    public static int Run()
    {
        MSG message;
        while (PInvoke.GetMessage(&message, default, 0, 0) > 0)
        {
            _ = PInvoke.TranslateMessage(&message);
            _ = PInvoke.DispatchMessage(&message);
        }
        return (int)message.wParam.Value;
    }

    public static void Quit()
    {
        if (IsCurrent)
            PInvoke.PostQuitMessage(0);
        else
            _ = PInvoke.PostThreadMessage(threadId, PInvoke.WM_QUIT, 0, 0);
    }

    public static void Post(SendOrPostCallback callback, object? state)
    {
        Work.Enqueue((callback, state));
        if (Interlocked.Exchange(ref workPosted, 1) == 0)
            _ = PInvoke.PostMessage(sinkHandle, PostedWork, 0, 0);
    }

    public static void Fail(Exception exception)
    {
        if (failure is null)
            throw exception;
        failure(exception);
    }

    public static event Action? TaskbarCreated;

    static void DrainWork()
    {
        Volatile.Write(ref workPosted, 0);
        while (Work.TryDequeue(out var item))
            item.Callback(item.State);
    }

    sealed class UiContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => UiThread.Post(d, state);

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (IsCurrent)
            {
                d(state);
                return;
            }
            using var done = new ManualResetEventSlim();
            Exception? thrown = null;
            UiThread.Post(
                _ =>
                {
                    try
                    {
                        d(state);
                    }
                    catch (Exception exception)
                    {
                        thrown = exception;
                    }
                    finally
                    {
                        done.Set();
                    }
                },
                null
            );
            done.Wait();
            if (thrown is not null)
                throw thrown;
        }

        public override SynchronizationContext CreateCopy() => this;
    }

    sealed class SinkWindow() : Win32Window(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW)
    {
        readonly uint taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");

        protected override LRESULT WndProc(uint message, WPARAM wParam, LPARAM lParam)
        {
            if (message == PostedWork)
            {
                DrainWork();
                return default;
            }
            if (message == PInvoke.WM_TIMER)
            {
                UiTimer.Fire(wParam.Value);
                return default;
            }
            if (message == taskbarCreated)
            {
                TaskbarCreated?.Invoke();
                return default;
            }
            if (message == TrayIcon.CallbackMessage)
            {
                TrayIcon.Handle(Handle, (uint)(lParam.Value & 0xFFFF));
                return default;
            }
            return base.WndProc(message, wParam, lParam);
        }
    }
}
