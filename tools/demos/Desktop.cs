using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class Desktop
{
    const uint INPUT_MOUSE = 0;
    const uint INPUT_KEYBOARD = 1;
    const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    const uint MOUSEEVENTF_LEFTUP = 0x0004;
    const uint KEYEVENTF_KEYUP = 0x0002;
    const uint KEYEVENTF_UNICODE = 0x0004;
    const int SW_RESTORE = 9;

    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    struct INPUT
    {
        [FieldOffset(0)]
        public uint type;

        [FieldOffset(8)]
        public MOUSEINPUT mi;

        [FieldOffset(8)]
        public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public override string ToString() =>
            Left + "," + Top + " " + (Right - Left) + "x" + (Bottom - Top);
    }

    public sealed class Window
    {
        public IntPtr Handle;
        public string Title = "";
        public RECT Bounds;
        public bool Visible;
        public string Class = "";
        public uint Dpi;

        public override string ToString() =>
            "0x"
            + Handle.ToString("X")
            + " "
            + Class
            + " visible="
            + Visible
            + " dpi="
            + Dpi
            + " "
            + Bounds
            + " \""
            + Title
            + "\"";
    }

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT point);

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr after,
        int x,
        int y,
        int cx,
        int cy,
        uint flags
    );

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    public static void Init() => SetProcessDpiAwarenessContext(new IntPtr(-4));

    [DllImport("user32.dll")]
    static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr param);

    public static List<Window> Windows(string processName) => Find(processName, children: false);

    public static List<Window> ChildWindows(string processName) =>
        Find(processName, children: true);

    static List<Window> Find(string processName, bool children)
    {
        var ids = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName(processName))
            ids.Add((uint)process.Id);
        var found = new List<Window>();
        EnumWindowsProc collect = (hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var id);
            if (ids.Contains(id))
                found.Add(Describe(hwnd));
            return true;
        };
        if (children)
            EnumWindows(
                (top, _) =>
                {
                    EnumChildWindows(top, collect, IntPtr.Zero);
                    return true;
                },
                IntPtr.Zero
            );
        else
            EnumWindows(collect, IntPtr.Zero);
        return found;
    }

    static Window Describe(IntPtr hwnd)
    {
        var title = new StringBuilder(512);
        GetWindowText(hwnd, title, title.Capacity);
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        GetWindowRect(hwnd, out var rect);
        return new Window
        {
            Handle = hwnd,
            Title = title.ToString(),
            Class = name.ToString(),
            Bounds = rect,
            Visible = IsWindowVisible(hwnd),
            Dpi = GetDpiForWindow(hwnd),
        };
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr dc, IntPtr value);

    [DllImport("gdi32.dll")]
    static extern bool BitBlt(
        IntPtr target,
        int x,
        int y,
        int width,
        int height,
        IntPtr source,
        int sourceX,
        int sourceY,
        uint operation
    );

    [DllImport("gdi32.dll")]
    static extern int GetDIBits(
        IntPtr dc,
        IntPtr bitmap,
        uint start,
        uint lines,
        int[] bits,
        ref BITMAPINFOHEADER info,
        uint usage
    );

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr value);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr dc);

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    static int[] Capture(int left, int top, int width, int height)
    {
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var previous = SelectObject(memory, bitmap);
        try
        {
            BitBlt(memory, 0, 0, width, height, screen, left, top, 0x00CC0020 | 0x40000000);
            SelectObject(memory, previous);
            var info = new BITMAPINFOHEADER
            {
                Size = Marshal.SizeOf<BITMAPINFOHEADER>(),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
            };
            var pixels = new int[width * height];
            GetDIBits(memory, bitmap, 0, (uint)height, pixels, ref info, 0);
            return pixels;
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action, uint param, string value, uint flags);

    [DllImport("user32.dll")]
    static extern bool SetSysColors(int count, int[] elements, uint[] colors);

    public static void PlainDesktop(byte red, byte green, byte blue)
    {
        SystemParametersInfo(0x0014, 0, "", 0x01 | 0x02);
        SetSysColors(1, new[] { 1 }, new[] { (uint)(red | green << 8 | blue << 16) });
    }

    public static List<int[]> Segments(int left, int right, int y, int iconSlot)
    {
        const int Rows = 8;
        var width = right - left;
        var pixels = Capture(left, y - Rows, width, 2 * Rows + 1);
        var background = (uint)pixels[Rows * width + width - 3];
        var ink = new bool[width];
        for (var row = 0; row <= 2 * Rows; row++)
        for (var x = 0; x < width; x++)
            if (Distance((uint)pixels[row * width + x], background) > 40)
                ink[x] = true;

        var pieces = Runs(ink, 6)
            .Where(piece => piece[1] - piece[0] + 1 > 2 && piece[1] >= iconSlot)
            .ToList();
        if (pieces.Count == 0)
            return new List<int[]>();
        var plus = pieces[^1];
        pieces.RemoveAt(pieces.Count - 1);
        var segments = new List<int[]>();
        foreach (var piece in pieces)
        {
            if (segments.Count > 0 && piece[0] - segments[^1][1] <= 12)
                segments[^1][1] = piece[1];
            else
                segments.Add(new[] { piece[0], piece[1] });
        }
        segments.Add(plus);
        return segments
            .Where(segment => segment[1] - segment[0] + 1 >= 8)
            .Select(segment => new[] { left + segment[0], left + segment[1] })
            .ToList();
    }

    static List<int[]> Runs(bool[] ink, int maxGap)
    {
        var runs = new List<int[]>();
        var start = -1;
        var last = -1;
        for (var i = 0; i < ink.Length; i++)
        {
            if (!ink[i])
                continue;
            if (start < 0 || i - last > maxGap)
            {
                if (start >= 0)
                    runs.Add(new[] { start, last });
                start = i;
            }
            last = i;
        }
        if (start >= 0)
            runs.Add(new[] { start, last });
        return runs;
    }

    static int Distance(uint a, uint b) =>
        Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF))
        + Math.Abs((int)(a >> 8 & 0xFF) - (int)(b >> 8 & 0xFF))
        + Math.Abs((int)(a >> 16 & 0xFF) - (int)(b >> 16 & 0xFF));

    public static void Place(IntPtr hwnd, int x, int y, int width, int height)
    {
        ShowWindow(hwnd, SW_RESTORE);
        SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, 0x0004 | 0x0010);
    }

    public static bool Focus(IntPtr hwnd)
    {
        if (GetForegroundWindow() == hwnd)
            return true;
        Key(0x12, true);
        Key(0x12, false);
        SetForegroundWindow(hwnd);
        Thread.Sleep(150);
        return GetForegroundWindow() == hwnd;
    }

    public static string Foreground()
    {
        var title = new StringBuilder(512);
        GetWindowText(GetForegroundWindow(), title, title.Capacity);
        return title.ToString();
    }

    public static void MoveTo(int x, int y, int milliseconds = 400)
    {
        GetCursorPos(out var start);
        var steps = Math.Max(1, milliseconds / 10);
        for (var i = 1; i <= steps; i++)
        {
            var t = (double)i / steps;
            var eased = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            SetCursorPos(
                (int)Math.Round(start.X + (x - start.X) * eased),
                (int)Math.Round(start.Y + (y - start.Y) * eased)
            );
            Thread.Sleep(10);
        }
    }

    public static void Click(int x, int y)
    {
        MoveTo(x, y);
        Thread.Sleep(120);
        Mouse(MOUSEEVENTF_LEFTDOWN);
        Thread.Sleep(60);
        Mouse(MOUSEEVENTF_LEFTUP);
    }

    public static void Drag(int fromX, int fromY, int toX, int toY, int milliseconds = 900)
    {
        MoveTo(fromX, fromY);
        Thread.Sleep(150);
        Mouse(MOUSEEVENTF_LEFTDOWN);
        Thread.Sleep(150);
        MoveTo(fromX + Math.Sign(toX - fromX) * 12, fromY + Math.Sign(toY - fromY) * 12, 100);
        MoveTo(toX, toY, milliseconds);
        Thread.Sleep(250);
        Mouse(MOUSEEVENTF_LEFTUP);
    }

    public static void Press(params ushort[] keys)
    {
        foreach (var key in keys)
            Key(key, true);
        Thread.Sleep(40);
        for (var i = keys.Length - 1; i >= 0; i--)
            Key(keys[i], false);
    }

    public static void Type(string text, int delay = 45)
    {
        foreach (var c in text)
        {
            var inputs = new INPUT[2];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].ki.wScan = c;
            inputs[0].ki.dwFlags = KEYEVENTF_UNICODE;
            inputs[1] = inputs[0];
            inputs[1].ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;
            Send(inputs);
            Thread.Sleep(delay);
        }
    }

    static void Key(ushort key, bool down)
    {
        var inputs = new INPUT[1];
        inputs[0].type = INPUT_KEYBOARD;
        inputs[0].ki.wVk = key;
        inputs[0].ki.dwFlags = down ? 0 : KEYEVENTF_KEYUP;
        Send(inputs);
    }

    static void Mouse(uint flags)
    {
        var inputs = new INPUT[1];
        inputs[0].type = INPUT_MOUSE;
        inputs[0].mi.dwFlags = flags;
        Send(inputs);
    }

    static void Send(INPUT[] inputs)
    {
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            throw new InvalidOperationException("SendInput failed: " + Marshal.GetLastWin32Error());
    }
}
