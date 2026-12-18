using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal sealed class TabGroup : IDisposable
{
    const int DefaultTitleBarHeightDip = 29;
    const int DefaultLeftInsetDip = 38;
    const int DefaultRightInsetDip = 280;
    const int MeasureAttempts = 10;
    const int ParkingGap = 1000;
    const int SettleMilliseconds = 2000;
    const int RevealWaitMilliseconds = 500;
    const int QuietMilliseconds = 300;
    const int CloseQuietMilliseconds = 10000;
    const int ClosingTimeoutMilliseconds = 15000;
    const int CoverTimeoutMilliseconds = 3000;
    const int FollowMilliseconds = 300;
    const int JoinCheckMilliseconds = 15000;
    const int ZoomCheckMilliseconds = 500;
    const int FocusMilliseconds = 1000;
    const int WindowButtonsDip = 138;

    readonly TabManager manager;
    TabStrip strip;
    TabStrip spare;
    readonly List<HWND> tabs = [];
    readonly HashSet<HWND> stashed = [];
    readonly Dictionary<HWND, int> closing = [];
    readonly Dictionary<HWND, string> identities = [];
    readonly Dictionary<HWND, Joining> joining = [];
    readonly HashSet<HWND> promptClosing = [];
    readonly UiTimer measureTimer = new() { Interval = 300 };
    readonly UiTimer coverTimer = new() { Interval = 100 };
    readonly UiTimer closeTimer = new() { Interval = ClosingTimeoutMilliseconds };
    readonly UiTimer zoomTimer = new() { Interval = ZoomCheckMilliseconds };

    Cover? cover;
    bool covering;
    HWND unplaced;
    int coverGeneration;
    readonly List<long> pending = [];
    readonly Dictionary<HWND, long> loading = [];
    bool probing;
    bool measuring;
    HWND coveredFrom;
    long coverUntil;
    HWND active;
    Rectangle frame;
    HWND settling;
    long settlingUntil;
    int failedMeasurements;
    int geometryChanges;
    int focusWatch;
    bool zoomChecking;
    bool released;
    HWND focusing;
    long focusUntil;
    (HWND Window, bool Maximized) placing;
    long lastTitleRead;
    (HWND Window, int Caption) observedCaption;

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

    public IReadOnlyList<HWND> Tabs => tabs;

    public HWND Active => active;

    public TabStrip Strip => strip;

    public bool Contains(HWND hwnd) => tabs.Contains(hwnd) || closing.ContainsKey(hwnd);

    public bool Accepts(HWND hwnd)
    {
        var member = tabs.FirstOrDefault(hwnd => PInvoke.IsWindow(hwnd));
        return member == default
            || string.Equals(
                Win.ProcessPath(member),
                Win.ProcessPath(hwnd),
                StringComparison.OrdinalIgnoreCase
            );
    }

    public void Load(IEnumerable<HWND> windows)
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

    public void Switch(HWND hwnd)
    {
        if (hwnd == active)
            manager.Windows.Enqueue(() => PInvoke.SetForegroundWindow(hwnd));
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

    public void Close(HWND hwnd)
    {
        if (tabs.Count > 1 && tabs.Contains(hwnd) && manager.WillPrompt(hwnd))
        {
            promptClosing.Add(hwnd);
            if (hwnd != active)
                Activate(hwnd, focus: true);
            PInvoke.PostMessage(hwnd, PInvoke.WM_CLOSE, default, default);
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
            var timeout = new UiTimer { Interval = ClosingTimeoutMilliseconds };
            timeout.Tick += (_, _) =>
            {
                timeout.Dispose();
                Reinstate(hwnd);
            };
            timeout.Start();
            PlaceStrip();
            strip.Invalidate();
        }
        PInvoke.PostMessage(hwnd, PInvoke.WM_CLOSE, default, default);
    }

    HWND Neighbour(int index) => tabs[index + 1 < tabs.Count ? index + 1 : index - 1];

    void Reinstate(HWND hwnd)
    {
        if (!closing.Remove(hwnd, out var index) || !PInvoke.IsWindow(hwnd))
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

    public void MoveTo(HWND hwnd, int index)
    {
        var from = tabs.IndexOf(hwnd);
        if (from >= 0 && index >= 0 && index < tabs.Count && from != index)
            Move(from, index);
    }

    public void BeginDrag(HWND hwnd, Point grab) => manager.BeginDrag(this, hwnd, grab);

    public async void NewTab()
    {
        manager.MarkFocused(this);
        CoverActive();
        var executable = active != default ? Win.ProcessPath(active) : null;
        var folder = active != default ? TitleParser.Folder(Win.Title(active)) : null;
        PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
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
        if (active == default || !PInvoke.IsWindowVisible(active) || PInvoke.IsIconic(active))
            return;
        pending.Add(FrameClock.Now);
        strip.Refresh();
        ShowCoverOver(active);
        coverTimer.Start();
    }

    void StartLoading(HWND hwnd)
    {
        if (pending.Count > 0)
        {
            loading[hwnd] = pending[0];
            pending.RemoveAt(0);
        }
        else
            loading[hwnd] = FrameClock.Now;
        coverTimer.Start();
    }

    void CheckCover()
    {
        var now = FrameClock.Now;
        if (covering && now >= coverUntil)
            DropCover();
        if (
            pending.RemoveAll(since => now >= since + CoverTimeoutMilliseconds) > 0
            && !strip.IsDisposed
        )
            strip.Invalidate();
        foreach (var (hwnd, since) in loading.ToList())
        {
            if (!PInvoke.IsWindow(hwnd) || now >= since + CoverTimeoutMilliseconds)
                EndLoading(hwnd);
        }
        ProbeActive();
        StopCoverTimerWhenIdle();
    }

    void ProbeActive()
    {
        var target = active;
        var waiting = (covering && target != coveredFrom) || loading.ContainsKey(target);
        if (probing || !waiting || !PInvoke.IsWindowVisible(target))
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

    void OnTitleBarDrawn(HWND hwnd)
    {
        if (covering && hwnd == active && hwnd != coveredFrom)
        {
            if (pending.Count > 0)
                MoveCover(hwnd);
            else
                DropCover();
        }
        EndLoading(hwnd);
        StopCoverTimerWhenIdle();
    }

    void MoveCover(HWND hwnd) => ShowCoverOver(hwnd);

    void ShowCoverOver(HWND hwnd)
    {
        var generation = ++coverGeneration;
        var bounds = TitleBarArea(hwnd);
        var hole = strip.ScreenBounds;
        covering = true;
        coveredFrom = hwnd;
        coverUntil = FrameClock.Now + CoverTimeoutMilliseconds;
        // Copying the screen waits for the compositor, which would stall the tab's insert animation.
        Task.Run(() => Cover.Capture(bounds, hole))
            .ContinueWith(
                task =>
                {
                    using var canvas = task.IsCompletedSuccessfully ? task.Result : null;
                    if (canvas is null || generation != coverGeneration || strip.IsDisposed)
                        return;
                    var next = Cover.Show(canvas, bounds);
                    cover?.Dispose();
                    cover = next;
                },
                TaskScheduler.FromCurrentSynchronizationContext()
            );
    }

    void EndLoading(HWND hwnd)
    {
        if (loading.Remove(hwnd) && !strip.IsDisposed)
            strip.Invalidate();
    }

    void StopCoverTimerWhenIdle()
    {
        if (!covering && pending.Count == 0 && loading.Count == 0)
            coverTimer.Stop();
    }

    void DropCover()
    {
        coverGeneration++;
        covering = false;
        cover?.Dispose();
        cover = null;
        StopCoverTimerWhenIdle();
        if (!strip.IsDisposed)
            strip.Invalidate();
    }

    public int PendingCount => pending.Count;

    public static HWND Placeholder(int index) => (HWND)(nint)(-1 - index);

    public static bool IsPlaceholder(HWND hwnd) => (nint)hwnd < 0;

    static int PendingIndex(HWND hwnd) => (int)(-1 - (nint)hwnd);

    public IReadOnlyCollection<HWND> LoadingTabs => loading.Keys;

    public bool IsLoading(HWND hwnd) =>
        IsPlaceholder(hwnd) ? PendingIndex(hwnd) < pending.Count : loading.ContainsKey(hwnd);

    public long LoadingSince(HWND hwnd) =>
        IsPlaceholder(hwnd)
            ? pending.ElementAtOrDefault(PendingIndex(hwnd))
            : loading.GetValueOrDefault(hwnd);

    static Rectangle TitleBarArea(HWND hwnd) =>
        PInvoke.IsZoomed(hwnd) ? Win.WorkArea(hwnd) : Win.VisibleBounds(hwnd);

    static bool IsVsCodeInternal(string name) =>
        name.Equals("ELECTRON_RUN_AS_NODE", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("VSCODE_", StringComparison.OrdinalIgnoreCase);

    public void RestoreAll()
    {
        var above = active;
        var bounds = frame;
        foreach (var hwnd in stashed.Where(hwnd => PInvoke.IsWindow(hwnd)).ToList())
        {
            Unstash(hwnd);
            manager.Windows.Enqueue(() =>
            {
                if (PInvoke.IsZoomed(hwnd))
                {
                    var maximized = Win.MaximizedBounds(above != default ? above : hwnd);
                    PInvoke.SetWindowPos(
                        hwnd,
                        above,
                        maximized.X,
                        maximized.Y,
                        maximized.Width,
                        maximized.Height,
                        SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                    );
                    Win.RepairMaximizedFrame(hwnd);
                }
                else if (!bounds.IsEmpty)
                    Win.SetVisibleBounds(hwnd, bounds, above, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
                else
                    PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWMAXIMIZED);
            });
        }
    }

    public void Dispose()
    {
        RestoreAll();
        Release();
    }

    public void Release()
    {
        released = true;
        closing.Clear();
        DropCover();
        coverTimer.Dispose();
        measureTimer.Dispose();
        closeTimer.Dispose();
        zoomTimer.Dispose();
        strip.Dispose();
        spare.Dispose();
    }

    public void OnForeground(HWND hwnd)
    {
        // Switching through tabs quickly reports each one coming to the front late, and following those would switch back.
        if (focusing != default && hwnd != focusing && Environment.TickCount64 < focusUntil)
            return;
        if (hwnd == focusing)
            focusing = default;
        promptClosing.RemoveWhere(tab => tab != hwnd);
        if (closeTimer.Enabled && stashed.Contains(hwnd))
            return;
        Reinstate(hwnd);
        if (hwnd == active)
            PlaceStrip();
        else
            Activate(hwnd, focus: false);
    }

    public void OnOwnedForeground(HWND owner, HWND dialog)
    {
        closeTimer.Stop();
        Reinstate(owner);
        Activate(owner, focus: false);
        if (Win.ClassName(dialog) != "#32770")
            return;
        var area = PInvoke.IsZoomed(owner) ? Win.WorkArea(owner) : Win.VisibleBounds(owner);
        PInvoke.GetWindowRect(dialog, out var rect);
        Rectangle bounds = rect;
        if (area.Contains(bounds))
            return;
        PInvoke.SetWindowPos(
            dialog,
            default,
            area.Left + (area.Width - bounds.Width) / 2,
            area.Top + (area.Height - bounds.Height) / 2,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOSIZE
                | SET_WINDOW_POS_FLAGS.SWP_NOZORDER
                | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
        );
    }

    public void OnHidden(HWND hwnd)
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
            PInvoke.PostMessage(tab, PInvoke.WM_CLOSE, default, default);
        var prompting = others.FirstOrDefault(manager.WillPrompt);
        if (prompting != default)
            Activate(prompting, focus: true);
    }

    void FinishGroupClose()
    {
        closeTimer.Stop();
        if (active != default && PInvoke.IsWindowVisible(active))
            return;
        var next = tabs.FirstOrDefault(tab => tab != active && PInvoke.IsWindow(tab));
        if (next != default)
            Activate(next, focus: true);
    }

    public void OnMoveSizeStart() => settling = default;

    public void OnLocationChange(HWND hwnd)
    {
        if (hwnd != active || stashed.Contains(hwnd))
            return;
        if (PInvoke.IsWindowVisible(hwnd) && !PInvoke.IsIconic(hwnd) && !PInvoke.IsZoomed(hwnd))
        {
            var bounds = Win.VisibleBounds(hwnd);
            if (hwnd == settling && Environment.TickCount64 < settlingUntil && !frame.IsEmpty)
            {
                var settled = frame;
                if (bounds != settled)
                    manager.Windows.Enqueue(() =>
                    {
                        if (
                            PInvoke.IsZoomed(hwnd)
                            || PInvoke.IsIconic(hwnd)
                            || Win.VisibleBounds(hwnd) == settled
                        )
                            return;
                        Win.SetVisibleBounds(
                            hwnd,
                            settled,
                            default,
                            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                        );
                    });
            }
            else
            {
                frame = bounds;
            }
        }
        PlaceStrip();
    }

    public void OnMinimize(HWND hwnd)
    {
        if (hwnd == active)
            PlaceStrip();
    }

    public void OnNameChange(HWND hwnd)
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

    bool IsAuxiliary(HWND hwnd, Joining join)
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

    void ReleaseAuxiliary(HWND hwnd, Joining join)
    {
        manager.MarkAuxiliary(hwnd);
        tabs.Remove(hwnd);
        identities.Remove(hwnd);
        EndLoading(hwnd);
        if (settling == hwnd)
            settling = default;
        if (hwnd == active)
        {
            var back = tabs.Contains(join.Previous) ? join.Previous : tabs.FirstOrDefault();
            if (back != default)
                Activate(back, focus: false);
            else
                active = default;
        }
        Unstash(hwnd);
        manager.Windows.Enqueue(() =>
        {
            if (!join.Zoomed && PInvoke.IsZoomed(hwnd))
                PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_RESTORE);
            Win.SetVisibleBounds(
                hwnd,
                join.Bounds,
                HWND.HWND_TOP,
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
            );
        });
        SaveOrder();
        PlaceStrip();
        strip.Invalidate();
    }

    public void Activate(HWND hwnd, bool focus)
    {
        manager.Transitions.Hold(hwnd, QuietMilliseconds);
        var previous = active;
        var anchor = hwnd;
        var maximized = PInvoke.IsZoomed(hwnd) || (frame.IsEmpty && stashed.Contains(hwnd));
        // Until its placement has run, the previous window still sits where VS Code or the parking put it.
        if (previous != default && previous != hwnd && previous == placing.Window)
        {
            anchor = previous;
            maximized = placing.Maximized;
        }
        else if (
            previous != default
            && previous != hwnd
            && PInvoke.IsWindowVisible(previous)
            && !PInvoke.IsIconic(previous)
            && !stashed.Contains(previous)
        )
        {
            anchor = previous;
            maximized = PInvoke.IsZoomed(previous);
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
                PInvoke.IsZoomed(hwnd),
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
        // A window the library still cloaks has VS Code's default size, so the strip moves over once it is in place.
        var hidden = Win.IsCloakedByOwner(hwnd);
        var swapped = !hidden && SwapStrips(previous, hwnd);
        if (hidden)
            unplaced = hwnd;
        Unstash(hwnd);

        var windows = manager.Windows;
        var bounds = frame;
        var placed = Rectangle.Empty;
        placing = (hwnd, maximized);
        windows.Enqueue(() => placed = Place(hwnd, maximized, bounds, anchor));
        After(() =>
        {
            if (placing.Window == hwnd)
                placing = default;
        });
        if (focus)
        {
            focusing = hwnd;
            focusUntil = long.MaxValue;
            windows.Enqueue(() => PInvoke.SetForegroundWindow(hwnd));
            After(() =>
            {
                if (focusing == hwnd)
                    focusUntil = Environment.TickCount64 + FocusMilliseconds;
            });
        }
        if (!hidden)
        {
            ParkOthers(hwnd, swapped ? spare : null, maximized, () => placed);
            return;
        }
        After(() =>
        {
            if (unplaced == hwnd)
                unplaced = default;
            if (hwnd != active)
            {
                TransitionHook.Reveal(hwnd);
                return;
            }
            var replaced = SwapStrips(strip.AttachedTo, hwnd) ? spare : null;
            PlaceStrip();
            strip.Refresh();
            TransitionHook.Reveal(hwnd);
            // Parking the old window before the new one shows would uncover whatever lies behind both.
            windows.Enqueue(() => WaitUntilShown(hwnd));
            ParkOthers(hwnd, replaced, maximized, () => placed);
        });
    }

    void ParkOthers(HWND hwnd, TabStrip? replaced, bool maximized, Func<Rectangle> placed)
    {
        var windows = manager.Windows;
        foreach (var tab in tabs.Where(tab => tab != hwnd && !stashed.Contains(tab)).ToList())
            Stash(tab);
        var parked = stashed.ToHashSet();
        windows.Enqueue(() =>
        {
            if (parked.Contains(PInvoke.GetForegroundWindow()))
                PInvoke.SetForegroundWindow(hwnd);
        });
        After(() =>
        {
            if (!maximized && frame.IsEmpty)
                frame = placed();
            if (replaced is not null && replaced != strip)
                replaced.HideStrip();
            ShowFocus();
            PlaceStrip();
            strip.Invalidate();
        });
    }

    void After(Action action) =>
        manager.Windows.Then(() =>
        {
            if (!released)
                action();
        });

    static void WaitUntilShown(HWND hwnd)
    {
        var until = Environment.TickCount64 + RevealWaitMilliseconds;
        while (
            PInvoke.IsWindow(hwnd) && Win.IsCloakedByOwner(hwnd) && Environment.TickCount64 < until
        )
            Thread.Sleep(5);
    }

    /// <summary>Puts a window where the group shows its active tab, and returns those bounds when it is not maximized.</summary>
    static Rectangle Place(HWND hwnd, bool maximized, Rectangle frame, HWND anchor)
    {
        if (maximized)
        {
            if (!PInvoke.IsZoomed(hwnd))
            {
                if (!frame.IsEmpty && !PInvoke.IsIconic(hwnd))
                    Win.SetVisibleBounds(
                        hwnd,
                        frame,
                        default,
                        SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                    );
                PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWMAXIMIZED);
            }
            else
            {
                var bounds = Win.MaximizedBounds(anchor);
                PInvoke.SetWindowPos(
                    hwnd,
                    HWND.HWND_TOP,
                    bounds.X,
                    bounds.Y,
                    bounds.Width,
                    bounds.Height,
                    SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
                );
            }
            Win.RepairMaximizedFrame(hwnd);
            return Rectangle.Empty;
        }
        if (PInvoke.IsIconic(hwnd) || PInvoke.IsZoomed(hwnd))
            PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        var target = frame.IsEmpty ? Win.VisibleBounds(hwnd) : frame;
        Win.SetVisibleBounds(
            hwnd,
            target,
            HWND.HWND_TOP,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
        );
        return target;
    }

    public void ShowFocus()
    {
        Interlocked.Increment(ref focusWatch);
        var focused = PInvoke.GetForegroundWindow() == active;
        if (active != default && manager.Colors(active, focused) is { } colors)
            strip.ApplyTheme(colors, manager.Hints(active), focused);
    }

    public void FollowFocus()
    {
        var window = active;
        var previous = strip.Colors.Background;
        var focused = PInvoke.GetForegroundWindow() == window;
        if (window == default || manager.Colors(window, focused) is not { } colors)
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

    static bool Repainted(HWND window, Point sample, Color previous, Color expected)
    {
        if (
            PInvoke.GetAncestor(PInvoke.WindowFromPoint(sample), GET_ANCESTOR_FLAGS.GA_ROOT)
            != window
        )
            return true;
        var pixel = Win.ScreenPixel(sample);
        return Distance(pixel, expected) < Distance(pixel, previous);
    }

    static int Distance(Color a, Color b) =>
        Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    bool SwapStrips(HWND previous, HWND hwnd)
    {
        if (spare.IsDisposed)
            spare = new TabStrip(this);
        if (
            previous == default
            || previous == hwnd
            || strip.AttachedTo != previous
            || !PInvoke.IsWindowVisible(strip.Handle)
        )
        {
            strip.Attach(hwnd);
            strip.Refresh();
            return false;
        }
        var zoomed = PInvoke.IsZoomed(previous);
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

    void Stash(HWND hwnd)
    {
        stashed.Add(hwnd);
        var parking = ParkingSpot(hwnd);
        manager.Windows.Enqueue(() =>
        {
            Win.SetToolWindow(hwnd, true);
            Taskbar.Remove(hwnd);
            PInvoke.SetWindowPos(
                hwnd,
                HWND.HWND_BOTTOM,
                parking.X,
                parking.Y,
                0,
                0,
                SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
            );
        });
    }

    void Unstash(HWND hwnd)
    {
        if (!stashed.Remove(hwnd) && !Win.IsStashed(hwnd))
            return;
        manager.Windows.Enqueue(() =>
        {
            Win.SetToolWindow(hwnd, false);
            Taskbar.Add(hwnd);
        });
    }

    Point ParkingSpot(HWND hwnd)
    {
        var anchor = active != default ? active : hwnd;
        var monitor = Win.MonitorBounds(anchor);
        var width = Win.OuterBounds(hwnd).Width;
        return new Point(
            monitor.Left + (monitor.Width - width) / 2,
            PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_YVIRTUALSCREEN)
                + PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYVIRTUALSCREEN)
                + ParkingGap
        );
    }

    public void Remove(HWND hwnd)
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

    public void Release(HWND hwnd) => Drop(hwnd, closed: false);

    void Drop(HWND hwnd, bool closed)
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
                active = default;
            if (tabs.Count > 0 && !closeTimer.Enabled)
                Activate(tabs[Math.Min(index, tabs.Count - 1)], focus: closed);
        }

        PlaceStrip();
        strip.Invalidate();
    }

    public void Float(HWND hwnd, Rectangle bounds)
    {
        if (!tabs.Contains(hwnd))
        {
            tabs.Add(hwnd);
            identities[hwnd] = TitleParser.Identity(Win.Title(hwnd));
        }
        active = hwnd;
        settling = default;
        manager.Transitions.Hold(hwnd, QuietMilliseconds);
        Unstash(hwnd);
        strip.Attach(hwnd);
        frame = bounds;
        manager.Windows.Enqueue(() =>
        {
            if (PInvoke.IsIconic(hwnd) || PInvoke.IsZoomed(hwnd))
                PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            Win.SetVisibleBounds(
                hwnd,
                bounds,
                HWND.HWND_TOP,
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
            );
            PInvoke.SetForegroundWindow(hwnd);
        });
        After(() =>
        {
            ShowFocus();
            PlaceStrip();
            strip.Invalidate();
        });
    }

    public void Insert(HWND hwnd, int index)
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
            active == default
            || bounds.IsEmpty
            || !Rectangle.Inflate(bounds, 0, Dip(8, Win.Scale(active))).Contains(cursor)
        )
            return false;
        var onStrip = new Point(cursor.X, Math.Clamp(cursor.Y, bounds.Top, bounds.Bottom - 1));
        return PInvoke.GetAncestor(PInvoke.WindowFromPoint(onStrip), GET_ANCESTOR_FLAGS.GA_ROOT)
            == active;
    }

    public Size RestoredSize(HWND hwnd)
    {
        var work = Win.WorkArea(hwnd);
        var size = frame.IsEmpty ? new Size(work.Width * 2 / 3, work.Height * 2 / 3) : frame.Size;
        return new Size(Math.Min(size.Width, work.Width), Math.Min(size.Height, work.Height));
    }

    void PlaceStrip()
    {
        // Until a new window is in place, the strip stays on the window that is still showing.
        if (active != default && active == unplaced)
            return;
        if (active == default || !PInvoke.IsWindowVisible(active))
        {
            strip.HideStrip();
            return;
        }
        if (PInvoke.IsIconic(active))
            return;

        var zoomed = PInvoke.IsZoomed(active);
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

    float StripScale(HWND hwnd, TitleBar bar, float scale) =>
        Math.Max(scale, (float)bar.Height / manager.Hints(hwnd).TitleBarHeight);

    public TitleBar Bar(HWND hwnd, bool zoomed, float scale) =>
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
            || measuring
            || measureTimer.Enabled
            || Environment.TickCount64 - lastTitleRead < ZoomCheckMilliseconds
            || window == default
            || PInvoke.GetForegroundWindow() != window
            || !PInvoke.IsWindowVisible(window)
            || PInvoke.IsIconic(window)
            || Win.IsCloakedByOwner(window)
            // The cover is a picture of an earlier title bar, and reading it would size the strip for that one.
            || covering
        )
            return;
        var zoomed = PInvoke.IsZoomed(window);
        var scale = Win.Scale(window);
        if (
            manager.KnownBar(window, zoomed, scale) is not { } bar
            || manager.Colors(window, focused: true) is not { } colors
        )
            return;
        var bounds = zoomed ? Win.WorkArea(window) : Win.VisibleBounds(window);
        var sample = new Point(bounds.Right - Dip(23, scale), bounds.Top + bar.Top + Dip(4, scale));
        if (
            PInvoke.GetAncestor(PInvoke.WindowFromPoint(sample), GET_ANCESTOR_FLAGS.GA_ROOT)
            != window
        )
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
        if (measuring)
        {
            measureTimer.Start();
            return;
        }
        if (active == default || !PInvoke.IsWindowVisible(active) || PInvoke.IsIconic(active))
            return;
        var target = active;
        var zoomed = PInvoke.IsZoomed(target);
        var window = zoomed ? Win.WorkArea(target) : Win.VisibleBounds(target);
        var scale = Win.Scale(target);
        var exclude = strip.TabAreaScreenBounds;
        var textHeight = manager.TextHeight(target, zoomed, scale);
        measuring = true;
        // The capture blocks until VS Code has drawn into it, so it stays off the thread that draws the strip.
        Task.Run(() => TitleBarProbe.Measure(target, window, scale, exclude, textHeight))
            .ContinueWith(
                task =>
                {
                    measuring = false;
                    if (strip.IsDisposed || target != active)
                        return;
                    if (task.IsCompletedSuccessfully && task.Result is { } bar)
                        ApplyTitleBar(target, zoomed, scale, bar);
                    else if (++failedMeasurements < MeasureAttempts)
                        measureTimer.Start();
                },
                TaskScheduler.FromCurrentSynchronizationContext()
            );
    }

    void ApplyTitleBar(HWND target, bool zoomed, float scale, TitleBar bar)
    {
        lastTitleRead = Environment.TickCount64;
        observedCaption = (target, bar.Height);
        var focused = PInvoke.GetForegroundWindow() == target;
        manager.RememberColors(target, focused, bar.Colors);
        strip.ApplyTheme(bar.Colors, manager.Hints(target), focused);
        if (bar.TextBeforeButtons)
            manager.MarkText(target, zoomed, scale, bar.Height);
        if (
            !manager.RememberBar(
                target,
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
        HWND Previous,
        string Title,
        Rectangle Bounds,
        bool Zoomed,
        long Until
    );
}
