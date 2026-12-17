using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace VsCodeTabs;

internal static unsafe class Taskbar
{
    static readonly Guid TaskbarListClass = new("56FDF344-FD6D-11d0-958A-006097C9A090");
    static ITaskbarList* list;

    public static void Add(HWND hwnd) => List->AddTab(hwnd);

    public static void Remove(HWND hwnd) => List->DeleteTab(hwnd);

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
