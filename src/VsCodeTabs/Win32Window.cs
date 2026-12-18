using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal abstract unsafe class Win32Window : IDisposable
{
    const string ClassName = "VsCodeTabs.Window";
    static readonly HCURSOR Arrow = PInvoke.LoadCursor(default, PInvoke.IDC_ARROW);
    static bool registered;

    readonly WINDOW_EX_STYLE exStyle;
    readonly WINDOW_STYLE style;
    readonly string title;
    HWND handle;
    GCHandle self;
    bool disposed;

    protected Win32Window(
        WINDOW_EX_STYLE exStyle,
        WINDOW_STYLE style = WINDOW_STYLE.WS_POPUP,
        string title = ""
    )
    {
        this.exStyle = exStyle;
        this.style = style;
        this.title = title;
    }

    public HWND Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (handle == default)
                CreateHandle();
            return handle;
        }
    }

    public bool IsHandleCreated => handle != default;

    public bool IsDisposed => disposed;

    public Size ClientSize
    {
        get
        {
            if (handle == default)
                return Size.Empty;
            _ = PInvoke.GetClientRect(handle, out var rect);
            return new Size(rect.right - rect.left, rect.bottom - rect.top);
        }
    }

    public void Invalidate()
    {
        if (handle != default)
            _ = PInvoke.InvalidateRect(handle, (RECT*)null, false);
    }

    public void Update()
    {
        if (handle != default)
            _ = PInvoke.UpdateWindow(handle);
    }

    public void Refresh()
    {
        Invalidate();
        Update();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        Dispose(true);
        if (handle != default)
            _ = PInvoke.DestroyWindow(handle);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing) { }

    protected virtual void OnHandleCreated() { }

    protected virtual LRESULT WndProc(uint message, WPARAM wParam, LPARAM lParam)
    {
        // DefWindowProc asks the parent first, and a VS Code window that has not drawn its page yet sets no cursor at all.
        if (message == PInvoke.WM_SETCURSOR && (lParam.Value & 0xFFFF) == PInvoke.HTCLIENT)
        {
            PInvoke.SetCursor(Arrow);
            return (LRESULT)1;
        }
        return PInvoke.DefWindowProc(handle, message, wParam, lParam);
    }

    void CreateHandle()
    {
        Register();
        self = GCHandle.Alloc(this);
        HWND created;
        fixed (char* className = ClassName)
        fixed (char* text = title)
            created = PInvoke.CreateWindowEx(
                exStyle,
                className,
                text,
                style,
                0,
                0,
                0,
                0,
                default,
                default,
                PInvoke.GetModuleHandle((PCWSTR)null),
                (void*)GCHandle.ToIntPtr(self)
            );
        if (created == default)
        {
            var error = Marshal.GetLastPInvokeError();
            self.Free();
            throw new Win32Exception(error);
        }
        OnHandleCreated();
    }

    void Detach(HWND hwnd)
    {
        _ = PInvoke.SetWindowLongPtr(hwnd, WINDOW_LONG_PTR_INDEX.GWLP_USERDATA, 0);
        handle = default;
        if (self.IsAllocated)
            self.Free();
    }

    static void Register()
    {
        if (registered)
            return;
        fixed (char* className = ClassName)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = WNDCLASS_STYLES.CS_DBLCLKS,
                lpfnWndProc = &Dispatch,
                hInstance = PInvoke.GetModuleHandle((PCWSTR)null),
                hCursor = Arrow,
                lpszClassName = className,
            };
            if (PInvoke.RegisterClassEx(windowClass) == 0)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        registered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT Dispatch(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            Win32Window? window;
            if (message == PInvoke.WM_NCCREATE)
            {
                var create = (CREATESTRUCTW*)lParam.Value;
                var pointer = (nint)create->lpCreateParams;
                window = (Win32Window?)GCHandle.FromIntPtr(pointer).Target;
                if (window is not null)
                    window.handle = hwnd;
                _ = PInvoke.SetWindowLongPtr(hwnd, WINDOW_LONG_PTR_INDEX.GWLP_USERDATA, pointer);
            }
            else
            {
                var pointer = PInvoke.GetWindowLongPtr(hwnd, WINDOW_LONG_PTR_INDEX.GWLP_USERDATA);
                window = pointer == 0 ? null : (Win32Window?)GCHandle.FromIntPtr(pointer).Target;
            }
            if (window is null)
                return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
            var result = window.WndProc(message, wParam, lParam);
            if (message == PInvoke.WM_NCDESTROY)
                window.Detach(hwnd);
            return result;
        }
        catch (Exception exception)
        {
            UiThread.Fail(exception);
            return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
        }
    }
}
