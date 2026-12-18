using System.Collections.Concurrent;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace VsCodeTabs;

/// <summary>
/// Adds and removes taskbar buttons on a thread of its own, in the order requested.
/// Each call waits for Explorer, which would otherwise stall the tab strip's animation.
/// </summary>
internal static unsafe class Taskbar
{
    const int FlushTimeoutMilliseconds = 2000;

    static readonly Guid TaskbarListClass = new("56FDF344-FD6D-11d0-958A-006097C9A090");
    static readonly BlockingCollection<(HWND Hwnd, bool Show)> Requests = [];
    static readonly Lock Gate = new();
    static Thread? thread;
    static ITaskbarList* list;

    public static void Add(HWND hwnd) => Queue(hwnd, show: true);

    public static void Remove(HWND hwnd) => Queue(hwnd, show: false);

    /// <summary>Waits until every queued request has reached the taskbar, so no window is left without its button.</summary>
    public static void Flush()
    {
        lock (Gate)
        {
            if (thread is null)
                return;
            Requests.CompleteAdding();
        }
        thread.Join(FlushTimeoutMilliseconds);
    }

    static void Queue(HWND hwnd, bool show)
    {
        lock (Gate)
        {
            if (Requests.IsAddingCompleted)
                return;
            if (thread is null)
            {
                thread = new Thread(Run) { IsBackground = true, Name = "Taskbar" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            Requests.Add((hwnd, show));
        }
    }

    static void Run()
    {
        foreach (var (hwnd, show) in Requests.GetConsumingEnumerable())
        {
            try
            {
                if (show)
                    List->AddTab(hwnd);
                else
                    List->DeleteTab(hwnd);
            }
            catch (Exception exception)
            {
                UiThread.Post(_ => UiThread.Fail(exception), null);
            }
        }
    }

    static ITaskbarList* List
    {
        get
        {
            if (list is not null)
                return list;
            var clsid = TaskbarListClass;
            var id = ITaskbarList.IID_Guid;
            void* created;
            PInvoke
                .CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &id, &created)
                .ThrowOnFailure();
            list = (ITaskbarList*)created;
            list->HrInit();
            return list;
        }
    }
}
