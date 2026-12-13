using System.Diagnostics;

namespace VsCodeTabs;

internal sealed class TabGroup : IDisposable
{
    const int DefaultTitleBarHeightDip = 29;
    const int DefaultLeftInsetDip = 38;
    const int DefaultRightInsetDip = 280;
    const int MeasureAttempts = 10;
    const int ParkingGap = 1000;
    const int SettleMilliseconds = 2000;
    const int QuietMilliseconds = 300;
    const int CloseQuietMilliseconds = 10000;
    const int ClosingTimeoutMilliseconds = 15000;
    const int CoverTimeoutMilliseconds = 3000;
    const int FollowMilliseconds = 300;
    const int JoinCheckMilliseconds = 15000;
    const int ZoomCheckMilliseconds = 500;
    const int WindowButtonsDip = 138;

    readonly TabManager manager;
    TabStrip strip;
    TabStrip spare;
    readonly List<IntPtr> tabs = [];
    readonly HashSet<IntPtr> stashed = [];
    readonly Dictionary<IntPtr, int> closing = [];
    readonly Dictionary<IntPtr, string> identities = [];
    readonly Dictionary<IntPtr, Joining> joining = [];
    readonly HashSet<IntPtr> promptClosing = [];
    readonly System.Windows.Forms.Timer measureTimer = new() { Interval = 300 };
    readonly System.Windows.Forms.Timer coverTimer = new() { Interval = 100 };
    readonly System.Windows.Forms.Timer closeTimer = new()
    {
        Interval = ClosingTimeoutMilliseconds,
    };
    readonly System.Windows.Forms.Timer zoomTimer = new() { Interval = ZoomCheckMilliseconds };

    Cover? cover;
    readonly List<long> pending = [];
    readonly Dictionary<IntPtr, long> loading = [];
    bool probing;
    IntPtr coveredFrom;
    long coverUntil;
    IntPtr active;
    Rectangle frame;
    IntPtr settling;
    long settlingUntil;
    int failedMeasurements;
    int geometryChanges;
    int focusWatch;
    bool zoomChecking;
    long lastTitleRead;
    (IntPtr Window, int Caption) observedCaption;

    public TabGroup(TabManager manager)
    {
        this.manager = manager;
        strip = new TabStrip(this);
        spare = new TabStrip(this);
        measureTimer.Tick += (_, _) =>
        {
            measureTimer.Stop();
            MeasureTitleBar();
        };
        coverTimer.Tick += (_, _) => CheckCover();
        closeTimer.Tick += (_, _) => FinishGroupClose();
        zoomTimer.Tick += (_, _) => CheckZoom();
        zoomTimer.Start();
    }

    public IReadOnlyList<IntPtr> Tabs => tabs;

    public IntPtr Active => active;

    public TabStrip Strip => strip;

    public bool Contains(IntPtr hwnd) => tabs.Contains(hwnd) || closing.ContainsKey(hwnd);

    public bool Accepts(IntPtr hwnd)
    {
        var member = tabs.FirstOrDefault(Native.IsWindow);
        return member == IntPtr.Zero
            || string.Equals(
                Win.ProcessPath(member),
                Win.ProcessPath(hwnd),
                StringComparison.OrdinalIgnoreCase
            );
    }

    public void Load(IEnumerable<IntPtr> windows)
    {
        foreach (var hwnd in windows)
        {
            Transitions.Enable(hwnd);
            tabs.Add(hwnd);
            if (Win.IsStashed(hwnd))
                stashed.Add(hwnd);
        }
        SortTabs();
    }

    public void Switch(IntPtr hwnd)
    {
        if (hwnd == active)
            Native.SetForegroundWindow(hwnd);
        else
            Activate(hwnd, focus: true);
    }

    public void Cycle(int step)
    {
        var index = tabs.IndexOf(active);
        if (index < 0 || tabs.Count < 2)
            return;
        var target = ((index + step) % tabs.Count + tabs.Count) % tabs.Count;
        if (target != index)
            Switch(tabs[target]);
    }

    public void Close(IntPtr hwnd)
    {
        if (tabs.Count > 1 && tabs.Contains(hwnd) && manager.WillPrompt(hwnd))
        {
            promptClosing.Add(hwnd);
            if (hwnd != active)
                Activate(hwnd, focus: true);
            Native.PostMessage(hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            return;
        }
        var index = tabs.IndexOf(hwnd);
        if (index >= 0 && tabs.Count > 1)
        {
            if (hwnd == active)
                Activate(Neighbour(index), focus: true);
            tabs.RemoveAt(index);
            closing[hwnd] = index;
            manager.Transitions.Hold(hwnd, CloseQuietMilliseconds);
            var timeout = new System.Windows.Forms.Timer { Interval = ClosingTimeoutMilliseconds };
            timeout.Tick += (_, _) =>
            {
                timeout.Dispose();
                Reinstate(hwnd);
            };
            timeout.Start();
            PlaceStrip();
            strip.Invalidate();
        }
        Native.PostMessage(hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    IntPtr Neighbour(int index) => tabs[index + 1 < tabs.Count ? index + 1 : index - 1];

    void Reinstate(IntPtr hwnd)
    {
        if (!closing.Remove(hwnd, out var index) || !Native.IsWindow(hwnd))
            return;
        tabs.Insert(Math.Min(index, tabs.Count), hwnd);
        PlaceStrip();
        strip.Invalidate();
    }

    public void Move(int from, int to)
    {
        var hwnd = tabs[from];
        tabs.RemoveAt(from);
        tabs.Insert(to, hwnd);
        SaveOrder();
        strip.Invalidate();
    }

    public void MoveTo(IntPtr hwnd, int index)
    {
        var from = tabs.IndexOf(hwnd);
        if (from >= 0 && index >= 0 && index < tabs.Count && from != index)
            Move(from, index);
    }

    public void BeginDrag(IntPtr hwnd, Point grab) => manager.BeginDrag(this, hwnd, grab);

    public async void NewTab()
    {
        manager.MarkFocused(this);
        CoverActive();
        var executable = active != IntPtr.Zero ? Win.ProcessPath(active) : null;
        var folder = active != IntPtr.Zero ? TitleParser.Folder(Win.Title(active)) : null;
        Native.AllowSetForegroundWindow(Native.ASFW_ANY);
        if (await CommandPipe.RequestNewWindow(folder ?? "", executable))
            return;
        var start = new ProcessStartInfo(executable ?? "code", "--new-window")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var name in start.Environment.Keys.Where(IsVsCodeInternal).ToList())
            start.Environment.Remove(name);
        Process.Start(start);
    }

    void CoverActive()
    {
        DropCover();
        if (active == IntPtr.Zero || !Native.IsWindowVisible(active) || Native.IsIconic(active))
            return;
        pending.Add(Environment.TickCount64);
        strip.Refresh();
        cover = Cover.Over(TitleBarArea(active), strip.ScreenBounds);
        coveredFrom = active;
        coverUntil = Environment.TickCount64 + CoverTimeoutMilliseconds;
        coverTimer.Start();
    }

    void StartLoading(IntPtr hwnd)
    {
        if (pending.Count > 0)
        {
            loading[hwnd] = pending[0];
            pending.RemoveAt(0);
        }
        else
            loading[hwnd] = Environment.TickCount64;
        coverTimer.Start();
    }

    void CheckCover()
    {
        var now = Environment.TickCount64;
        if (cover is not null && now >= coverUntil)
            DropCover();
        if (
            pending.RemoveAll(since => now >= since + CoverTimeoutMilliseconds) > 0
            && !strip.IsDisposed
        )
            strip.Invalidate();
        foreach (var (hwnd, since) in loading.ToList())
        {
            if (!Native.IsWindow(hwnd) || now >= since + CoverTimeoutMilliseconds)
                EndLoading(hwnd);
        }
        ProbeActive();
        StopCoverTimerWhenIdle();
    }

    void ProbeActive()
    {
        var target = active;
        var waiting = (cover is not null && target != coveredFrom) || loading.ContainsKey(target);
        if (probing || !waiting || !Native.IsWindowVisible(target))
            return;
        probing = true;
        var area = TitleBarArea(target);
        var scale = Win.Scale(target);
        var exclude = strip.TabAreaScreenBounds;
        Task.Run(() => TitleBarProbe.Measure(target, area, scale, exclude) is not null)
            .ContinueWith(
                task =>
                {
                    probing = false;
                    if (task.IsCompletedSuccessfully && task.Result && !strip.IsDisposed)
                        OnTitleBarDrawn(target);
                },
                TaskScheduler.FromCurrentSynchronizationContext()
            );
    }

    void OnTitleBarDrawn(IntPtr hwnd)
    {
        if (cover is not null && hwnd == active && hwnd != coveredFrom)
        {
            if (pending.Count > 0)
                MoveCover(hwnd);
            else
                DropCover();
        }
        EndLoading(hwnd);
        StopCoverTimerWhenIdle();
    }

    void MoveCover(IntPtr hwnd)
    {
        var next = Cover.Over(TitleBarArea(hwnd), strip.ScreenBounds);
        cover?.Dispose();
        cover = next;
        coveredFrom = hwnd;
        coverUntil = Environment.TickCount64 + CoverTimeoutMilliseconds;
    }

    void EndLoading(IntPtr hwnd)
    {
        if (loading.Remove(hwnd) && !strip.IsDisposed)
            strip.Invalidate();
    }

    void StopCoverTimerWhenIdle()
    {
        if (cover is null && pending.Count == 0 && loading.Count == 0)
            coverTimer.Stop();
    }

    void DropCover()
    {
        cover?.Dispose();
        cover = null;
        StopCoverTimerWhenIdle();
        if (!strip.IsDisposed)
            strip.Invalidate();
    }

    public int PendingCount => pending.Count;

    public static IntPtr Placeholder(int index) => new(-1 - index);

    public static bool IsPlaceholder(IntPtr hwnd) => hwnd.ToInt64() < 0;

    static int PendingIndex(IntPtr hwnd) => (int)(-1 - hwnd.ToInt64());

    public IReadOnlyCollection<IntPtr> LoadingTabs => loading.Keys;

    public bool IsLoading(IntPtr hwnd) =>
        IsPlaceholder(hwnd) ? PendingIndex(hwnd) < pending.Count : loading.ContainsKey(hwnd);

    public long LoadingSince(IntPtr hwnd) =>
        IsPlaceholder(hwnd)
            ? pending.ElementAtOrDefault(PendingIndex(hwnd))
            : loading.GetValueOrDefault(hwnd);

    static Rectangle TitleBarArea(IntPtr hwnd) =>
        Native.IsZoomed(hwnd) ? Win.WorkArea(hwnd) : Win.VisibleBounds(hwnd);

    static bool IsVsCodeInternal(string name) =>
        name.Equals("ELECTRON_RUN_AS_NODE", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("VSCODE_", StringComparison.OrdinalIgnoreCase);

    public void RestoreAll()
    {
        foreach (var hwnd in stashed.Where(Native.IsWindow).ToList())
        {
            Unstash(hwnd);
            if (Native.IsZoomed(hwnd))
            {
                var bounds = Win.MaximizedBounds(active != IntPtr.Zero ? active : hwnd);
                Native.SetWindowPos(
                    hwnd,
                    active,
                    bounds.X,
                    bounds.Y,
                    bounds.Width,
                    bounds.Height,
                    Native.SWP_NOACTIVATE
                );
                Win.RepairMaximizedFrame(hwnd);
            }
            else if (!frame.IsEmpty)
                Win.SetVisibleBounds(hwnd, frame, active, Native.SWP_NOACTIVATE);
            else
                Native.ShowWindow(hwnd, Native.SW_SHOWMAXIMIZED);
        }
    }

    public void Dispose()
    {
        RestoreAll();
        Release();
    }

    public void Release()
    {
        closing.Clear();
        DropCover();
        coverTimer.Dispose();
        measureTimer.Dispose();
        closeTimer.Dispose();
        zoomTimer.Dispose();
        strip.Dispose();
        spare.Dispose();
    }

    public void OnForeground(IntPtr hwnd)
    {
        promptClosing.RemoveWhere(tab => tab != hwnd);
        if (closeTimer.Enabled && stashed.Contains(hwnd))
            return;
        Reinstate(hwnd);
        if (hwnd == active)
            PlaceStrip();
        else
            Activate(hwnd, focus: false);
    }

    public void OnOwnedForeground(IntPtr owner, IntPtr dialog)
    {
        closeTimer.Stop();
        Reinstate(owner);
        Activate(owner, focus: false);
        if (Win.ClassName(dialog) != "#32770")
            return;
        var area = Native.IsZoomed(owner) ? Win.WorkArea(owner) : Win.VisibleBounds(owner);
        Native.GetWindowRect(dialog, out var rect);
        var bounds = rect.ToRectangle();
        if (area.Contains(bounds))
            return;
        Native.SetWindowPos(
            dialog,
            IntPtr.Zero,
            area.Left + (area.Width - bounds.Width) / 2,
            area.Top + (area.Height - bounds.Height) / 2,
            0,
            0,
            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE
        );
    }

    public void OnHidden(IntPtr hwnd)
    {
        if (promptClosing.Remove(hwnd))
        {
            Win.Forget(hwnd);
            Drop(hwnd, closed: true);
            return;
        }
        if (hwnd != active || !tabs.Contains(hwnd) || tabs.Count < 2)
            return;
        closeTimer.Stop();
        closeTimer.Start();
        var others = tabs.Where(tab => tab != hwnd).ToList();
        foreach (var tab in others)
            Native.PostMessage(tab, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        var prompting = others.FirstOrDefault(manager.WillPrompt);
        if (prompting != IntPtr.Zero)
            Activate(prompting, focus: true);
    }

    void FinishGroupClose()
    {
        closeTimer.Stop();
        if (active != IntPtr.Zero && Native.IsWindowVisible(active))
            return;
        var next = tabs.FirstOrDefault(tab => tab != active && Native.IsWindow(tab));
        if (next != IntPtr.Zero)
            Activate(next, focus: true);
    }

    public void OnMoveSizeStart() => settling = IntPtr.Zero;

    public void OnLocationChange(IntPtr hwnd)
    {
        if (hwnd != active || stashed.Contains(hwnd))
            return;
        if (Native.IsWindowVisible(hwnd) && !Native.IsIconic(hwnd) && !Native.IsZoomed(hwnd))
        {
            var bounds = Win.VisibleBounds(hwnd);
            if (hwnd == settling && Environment.TickCount64 < settlingUntil && !frame.IsEmpty)
            {
                if (bounds != frame)
                    Win.SetVisibleBounds(
                        hwnd,
                        frame,
                        IntPtr.Zero,
                        Native.SWP_NOZORDER | Native.SWP_NOACTIVATE
                    );
            }
            else
            {
                frame = bounds;
            }
        }
        PlaceStrip();
    }

    public void OnMinimize(IntPtr hwnd)
    {
        if (hwnd == active)
            PlaceStrip();
    }

    public void OnNameChange(IntPtr hwnd)
    {
        if (joining.TryGetValue(hwnd, out var join) && IsAuxiliary(hwnd, join))
        {
            ReleaseAuxiliary(hwnd, join);
            return;
        }
        var identity = TitleParser.Identity(Win.Title(hwnd));
        if (identities.GetValueOrDefault(hwnd) != identity)
        {
            identities[hwnd] = identity;
            SaveOrder();
            PlaceStrip();
        }
        strip.Invalidate();
    }

    bool IsAuxiliary(IntPtr hwnd, Joining join)
    {
        var title = Win.Title(hwnd);
        var current = Environment.TickCount64 < join.Until;
        if (title == join.Title && current)
            return false;
        joining.Remove(hwnd);
        return current
            && TitleParser.Folder(title) is { } folder
            && manager.ShowsFolder(hwnd, folder);
    }

    void ReleaseAuxiliary(IntPtr hwnd, Joining join)
    {
        manager.MarkAuxiliary(hwnd);
        tabs.Remove(hwnd);
        identities.Remove(hwnd);
        EndLoading(hwnd);
        if (settling == hwnd)
            settling = IntPtr.Zero;
        if (hwnd == active)
        {
            var back = tabs.Contains(join.Previous) ? join.Previous : tabs.FirstOrDefault();
            if (back != IntPtr.Zero)
                Activate(back, focus: false);
            else
                active = IntPtr.Zero;
        }
        Unstash(hwnd);
        if (!join.Zoomed && Native.IsZoomed(hwnd))
            Native.ShowWindow(hwnd, Native.SW_RESTORE);
        Win.SetVisibleBounds(
            hwnd,
            join.Bounds,
            Native.HWND_TOP,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW
        );
        SaveOrder();
        PlaceStrip();
        strip.Invalidate();
    }

    public void Activate(IntPtr hwnd, bool focus)
    {
        manager.Transitions.Hold(hwnd, QuietMilliseconds);
        var previous = active;
        var anchor = hwnd;
        var maximized = Native.IsZoomed(hwnd) || (frame.IsEmpty && stashed.Contains(hwnd));
        if (
            previous != IntPtr.Zero
            && previous != hwnd
            && Native.IsWindowVisible(previous)
            && !Native.IsIconic(previous)
            && !stashed.Contains(previous)
        )
        {
            anchor = previous;
            maximized = Native.IsZoomed(previous);
            if (!maximized)
                frame = Win.VisibleBounds(previous);
        }

        if (!tabs.Contains(hwnd))
        {
            manager.Transitions.ReleaseAfter(hwnd, QuietMilliseconds);
            joining[hwnd] = new Joining(
                previous,
                Win.Title(hwnd),
                Win.VisibleBounds(hwnd),
                Native.IsZoomed(hwnd),
                Environment.TickCount64 + JoinCheckMilliseconds
            );
            tabs.Add(hwnd);
            identities[hwnd] = TitleParser.Identity(Win.Title(hwnd));
            SaveOrder();
            settling = hwnd;
            settlingUntil = Environment.TickCount64 + SettleMilliseconds;
            StartLoading(hwnd);
        }
        active = hwnd;
        var swapped = SwapStrips(previous, hwnd);
        Unstash(hwnd);

        if (maximized)
        {
            if (!Native.IsZoomed(hwnd))
            {
                if (!frame.IsEmpty && !Native.IsIconic(hwnd))
                    Win.SetVisibleBounds(
                        hwnd,
                        frame,
                        IntPtr.Zero,
                        Native.SWP_NOZORDER | Native.SWP_NOACTIVATE
                    );
                Native.ShowWindow(hwnd, Native.SW_SHOWMAXIMIZED);
            }
            else
            {
                var bounds = Win.MaximizedBounds(anchor);
                Native.SetWindowPos(
                    hwnd,
                    Native.HWND_TOP,
                    bounds.X,
                    bounds.Y,
                    bounds.Width,
                    bounds.Height,
                    Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW
                );
            }
            Win.RepairMaximizedFrame(hwnd);
        }
        else
        {
            if (Native.IsIconic(hwnd) || Native.IsZoomed(hwnd))
                Native.ShowWindow(hwnd, Native.SW_SHOWNOACTIVATE);
            var current = Win.VisibleBounds(hwnd);
            if (frame.IsEmpty)
                frame = current;
            Win.SetVisibleBounds(
                hwnd,
                frame,
                Native.HWND_TOP,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW
            );
        }

        if (focus)
            Native.SetForegroundWindow(hwnd);

        foreach (var tab in tabs.Where(tab => tab != hwnd && !stashed.Contains(tab)).ToList())
            Stash(tab);
        if (stashed.Contains(Native.GetForegroundWindow()))
            Native.SetForegroundWindow(hwnd);

        if (swapped)
            spare.HideStrip();
        ShowFocus();
        PlaceStrip();
        strip.Invalidate();
    }

    public void ShowFocus()
    {
        Interlocked.Increment(ref focusWatch);
        var focused = Native.GetForegroundWindow() == active;
        if (active != IntPtr.Zero && manager.Colors(active, focused) is { } colors)
            strip.ApplyTheme(colors, manager.Hints(active), focused);
    }

    public void FollowFocus()
    {
        var window = active;
        var previous = strip.Colors.Background;
        var focused = Native.GetForegroundWindow() == window;
        if (window == IntPtr.Zero || manager.Colors(window, focused) is not { } colors)
            return;
        var expected = colors.Background;
        if (expected.ToArgb() == previous.ToArgb())
        {
            strip.ApplyTheme(colors, manager.Hints(window), focused);
            return;
        }
        var bounds = strip.ScreenBounds;
        if (bounds.IsEmpty)
        {
            ShowFocus();
            return;
        }
        var sample = new Point(
            bounds.Right + Dip(4, Win.Scale(window)),
            bounds.Top + bounds.Height / 2
        );
        var watch = Interlocked.Increment(ref focusWatch);
        var ui = SynchronizationContext.Current!;
        Task.Run(() =>
        {
            var deadline = Environment.TickCount64 + FollowMilliseconds;
            while (
                Environment.TickCount64 < deadline
                && Volatile.Read(ref focusWatch) == watch
                && !Repainted(window, sample, previous, expected)
            ) { }
            ui.Post(
                _ =>
                {
                    if (focusWatch == watch && active == window)
                        strip.ApplyTheme(colors, manager.Hints(window), focused);
                },
                null
            );
        });
    }

    static bool Repainted(IntPtr window, Point sample, Color previous, Color expected)
    {
        if (Native.GetAncestor(Native.WindowFromPoint(sample), Native.GA_ROOT) != window)
            return true;
        var pixel = Win.ScreenPixel(sample);
        return Distance(pixel, expected) < Distance(pixel, previous);
    }

    static int Distance(Color a, Color b) =>
        Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    bool SwapStrips(IntPtr previous, IntPtr hwnd)
    {
        if (spare.IsDisposed)
            spare = new TabStrip(this);
        if (
            previous == IntPtr.Zero
            || previous == hwnd
            || strip.AttachedTo != previous
            || !Native.IsWindowVisible(strip.Handle)
        )
        {
            strip.Attach(hwnd);
            strip.Refresh();
            return false;
        }
        var zoomed = Native.IsZoomed(previous);
        var scale = Win.Scale(previous);
        var target = Bar(hwnd, zoomed, scale);
        spare.Mirror(
            strip,
            hwnd,
            Bar(previous, zoomed, scale),
            target,
            StripScale(hwnd, target, scale)
        );
        (strip, spare) = (spare, strip);
        return true;
    }

    void Stash(IntPtr hwnd)
    {
        stashed.Add(hwnd);
        Win.SetToolWindow(hwnd, true);
        Taskbar.Remove(hwnd);
        var parking = ParkingSpot(hwnd);
        Native.SetWindowPos(
            hwnd,
            Native.HWND_BOTTOM,
            parking.X,
            parking.Y,
            0,
            0,
            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE
        );
    }

    void Unstash(IntPtr hwnd)
    {
        if (!stashed.Remove(hwnd) && !Win.IsStashed(hwnd))
            return;
        Win.SetToolWindow(hwnd, false);
        Taskbar.Add(hwnd);
    }

    Point ParkingSpot(IntPtr hwnd)
    {
        var anchor = active != IntPtr.Zero ? active : hwnd;
        var monitor = Win.MonitorBounds(anchor);
        var width = Win.OuterBounds(hwnd).Width;
        return new Point(
            monitor.Left + (monitor.Width - width) / 2,
            SystemInformation.VirtualScreen.Bottom + ParkingGap
        );
    }

    public void Remove(IntPtr hwnd)
    {
        if (!Contains(hwnd))
            return;
        if (closing.Remove(hwnd))
        {
            stashed.Remove(hwnd);
            identities.Remove(hwnd);
        }
        Win.Forget(hwnd);
        if (strip.IsDisposed)
            strip = new TabStrip(this);
        if (spare.IsDisposed)
            spare = new TabStrip(this);
        Drop(hwnd, closed: true);
    }

    public void Release(IntPtr hwnd) => Drop(hwnd, closed: false);

    void Drop(IntPtr hwnd, bool closed)
    {
        var index = tabs.IndexOf(hwnd);
        if (index < 0)
            return;

        tabs.RemoveAt(index);
        stashed.Remove(hwnd);
        identities.Remove(hwnd);
        joining.Remove(hwnd);

        if (hwnd == active)
        {
            if (closed || tabs.Count == 0)
                active = IntPtr.Zero;
            if (tabs.Count > 0 && !closeTimer.Enabled)
                Activate(tabs[Math.Min(index, tabs.Count - 1)], focus: closed);
        }

        PlaceStrip();
        strip.Invalidate();
    }

    public void Float(IntPtr hwnd, Rectangle bounds)
    {
        if (!tabs.Contains(hwnd))
        {
            tabs.Add(hwnd);
            identities[hwnd] = TitleParser.Identity(Win.Title(hwnd));
        }
        active = hwnd;
        settling = IntPtr.Zero;
        manager.Transitions.Hold(hwnd, QuietMilliseconds);
        Unstash(hwnd);
        strip.Attach(hwnd);
        if (Native.IsIconic(hwnd) || Native.IsZoomed(hwnd))
            Native.ShowWindow(hwnd, Native.SW_SHOWNOACTIVATE);
        frame = bounds;
        Win.SetVisibleBounds(
            hwnd,
            frame,
            Native.HWND_TOP,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW
        );
        Native.SetForegroundWindow(hwnd);
        ShowFocus();
        PlaceStrip();
        strip.Invalidate();
    }

    public void Insert(IntPtr hwnd, int index)
    {
        tabs.Insert(Math.Clamp(index, 0, tabs.Count), hwnd);
        identities[hwnd] = TitleParser.Identity(Win.Title(hwnd));
        SaveOrder();
        Activate(hwnd, focus: true);
    }

    public bool AcceptsDrop(Point cursor)
    {
        var bounds = strip.ScreenBounds;
        if (
            active == IntPtr.Zero
            || bounds.IsEmpty
            || !Rectangle.Inflate(bounds, 0, Dip(8, Win.Scale(active))).Contains(cursor)
        )
            return false;
        var onStrip = new Point(cursor.X, Math.Clamp(cursor.Y, bounds.Top, bounds.Bottom - 1));
        return Native.GetAncestor(Native.WindowFromPoint(onStrip), Native.GA_ROOT) == active;
    }

    public Size RestoredSize(IntPtr hwnd)
    {
        var work = Win.WorkArea(hwnd);
        var size = frame.IsEmpty ? new Size(work.Width * 2 / 3, work.Height * 2 / 3) : frame.Size;
        return new Size(Math.Min(size.Width, work.Width), Math.Min(size.Height, work.Height));
    }

    void PlaceStrip()
    {
        if (active == IntPtr.Zero || !Native.IsWindowVisible(active))
        {
            strip.HideStrip();
            return;
        }
        if (Native.IsIconic(active))
            return;

        var zoomed = Native.IsZoomed(active);
        var window = zoomed ? Win.WorkArea(active) : Win.VisibleBounds(active);
        if (!zoomed && window == Win.MonitorBounds(active))
        {
            strip.HideStrip();
            return;
        }

        var scale = Win.Scale(active);
        var bar = Bar(active, zoomed, scale);
        var available = window.Width - bar.RightInset;
        var bounds = new Rectangle(
            window.Left,
            window.Top + bar.Top,
            Math.Max(0, available),
            bar.Height
        );

        strip.Attach(active);
        strip.Place(bounds, StripScale(active, bar, scale), bar.LeftInset, Win.TopBorder(active));
        ScheduleMeasure();
    }

    float StripScale(IntPtr hwnd, TitleBar bar, float scale) =>
        Math.Max(scale, (float)bar.Height / manager.Hints(hwnd).TitleBarHeight);

    public TitleBar Bar(IntPtr hwnd, bool zoomed, float scale) =>
        manager.KnownBar(hwnd, zoomed, scale)
        ?? new TitleBar(
            zoomed ? 0 : 1,
            Dip(DefaultTitleBarHeightDip, scale),
            Dip(DefaultLeftInsetDip, scale),
            Dip(DefaultRightInsetDip, scale),
            default
        );

    void CheckZoom()
    {
        var window = active;
        if (
            zoomChecking
            || probing
            || measureTimer.Enabled
            || Environment.TickCount64 - lastTitleRead < ZoomCheckMilliseconds
            || window == IntPtr.Zero
            || Native.GetForegroundWindow() != window
            || !Native.IsWindowVisible(window)
            || Native.IsIconic(window)
        )
            return;
        var zoomed = Native.IsZoomed(window);
        var scale = Win.Scale(window);
        if (
            manager.KnownBar(window, zoomed, scale) is not { } bar
            || manager.Colors(window, focused: true) is not { } colors
        )
            return;
        var bounds = zoomed ? Win.WorkArea(window) : Win.VisibleBounds(window);
        var sample = new Point(bounds.Right - Dip(23, scale), bounds.Top + bar.Top + Dip(4, scale));
        if (Native.GetAncestor(Native.WindowFromPoint(sample), Native.GA_ROOT) != window)
            return;
        zoomChecking = true;
        Task.Run(() => TitleBarProbe.ScreenCaption(bounds, bar.Top, scale, colors.Background))
            .ContinueWith(
                task =>
                {
                    zoomChecking = false;
                    lastTitleRead = Environment.TickCount64;
                    if (
                        strip.IsDisposed
                        || !task.IsCompletedSuccessfully
                        || task.Result is not { } caption
                        || active != window
                        || observedCaption == (window, caption)
                    )
                        return;
                    observedCaption = (window, caption);
                    if (
                        manager.KnownBar(window, zoomed, scale) is not { } current
                        || caption == current.Height
                    )
                        return;
                    var ratio = (float)caption / current.Height;
                    var buttons = Math.Min(current.RightInset, Dip(WindowButtonsDip, scale));
                    manager.RememberBar(
                        window,
                        zoomed,
                        scale,
                        current with
                        {
                            Height = caption,
                            LeftInset = (int)Math.Round(current.LeftInset * ratio),
                            RightInset =
                                buttons + (int)Math.Round((current.RightInset - buttons) * ratio),
                        }
                    );
                    PlaceStrip();
                },
                TaskScheduler.FromCurrentSynchronizationContext()
            );
    }

    public void ScheduleMeasure()
    {
        failedMeasurements = 0;
        measureTimer.Stop();
        measureTimer.Start();
    }

    void MeasureTitleBar()
    {
        if (active == IntPtr.Zero || !Native.IsWindowVisible(active) || Native.IsIconic(active))
            return;
        var zoomed = Native.IsZoomed(active);
        var window = zoomed ? Win.WorkArea(active) : Win.VisibleBounds(active);
        var scale = Win.Scale(active);
        if (
            TitleBarProbe.Measure(
                active,
                window,
                scale,
                strip.TabAreaScreenBounds,
                manager.TextHeight(active, zoomed, scale)
            )
            is not { } bar
        )
        {
            if (++failedMeasurements < MeasureAttempts)
                measureTimer.Start();
            return;
        }
        lastTitleRead = Environment.TickCount64;
        observedCaption = (active, bar.Height);
        var focused = Native.GetForegroundWindow() == active;
        manager.RememberColors(active, focused, bar.Colors);
        strip.ApplyTheme(bar.Colors, manager.Hints(active), focused);
        if (bar.TextBeforeButtons)
            manager.MarkText(active, zoomed, scale, bar.Height);
        if (
            !manager.RememberBar(
                active,
                zoomed,
                scale,
                bar with
                {
                    Colors = default,
                    TextBeforeButtons = false,
                }
            )
        )
        {
            geometryChanges = 0;
            return;
        }
        PlaceStrip();
        if (++geometryChanges >= MeasureAttempts)
            measureTimer.Stop();
    }

    static int Dip(int value, float scale) => (int)Math.Round(value * scale);

    void SortTabs()
    {
        foreach (var hwnd in tabs)
            identities[hwnd] = TitleParser.Identity(Win.Title(hwnd));
        var sorted = tabs.OrderBy(hwnd => manager.Rank(identities[hwnd])).ToList();
        tabs.Clear();
        tabs.AddRange(sorted);
    }

    void SaveOrder() =>
        manager.SaveOrder(
            tabs.Select(hwnd =>
                identities.GetValueOrDefault(hwnd) ?? TitleParser.Identity(Win.Title(hwnd))
            )
        );

    readonly record struct Joining(
        IntPtr Previous,
        string Title,
        Rectangle Bounds,
        bool Zoomed,
        long Until
    );
}
