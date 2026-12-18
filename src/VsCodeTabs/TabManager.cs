using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal sealed unsafe class TabManager : IDisposable
{
    const int IdleSecondsBeforeExit = 10;
    const int ExtensionGraceSeconds = 15;
    const int UninstallCheckMilliseconds = 250;
    const int UninstallChecks = 12;
    const int RememberedFolders = 100;
    const int GrabLimitDip = 100;
    const int NewWindowQuietMilliseconds = 15000;

    static readonly string DefaultStateDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "vscode-tabs"
    );

    readonly List<TabGroup> groups = [];
    readonly List<HWINEVENTHOOK> hooks = [];
    readonly Queue<(uint Event, HWND Hwnd)> pending = new();
    readonly Dictionary<(HWND Hwnd, bool Focused), TitleColors> titleColors = [];
    readonly Dictionary<bool, TitleColors> lastTitleColors = [];
    readonly Dictionary<string, ThemeHints> themeHints = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> ready = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<object, Host> hosts = [];
    readonly Dictionary<object, TitleFormat> titleFormats = [];
    readonly HashSet<HWND> auxiliary = [];
    readonly TransitionHook transitionHook = new(AppContext.BaseDirectory);
    readonly UiTimer pruneTimer = new() { Interval = 1000 };
    readonly UiTimer dragTimer = new() { Interval = 10 };
    readonly string stateDirectory;
    readonly string statePath;

    static TabManager? current;

    SynchronizationContext? context;
    List<string> savedOrder = [];
    TabGroup? focused;
    TabGroup? dragGroup;
    HWND dragWindow;
    Point dragGrab;
    TabGhost? ghost;
    TabGroup? dropTarget;
    (uint Event, HWND Hwnd) lastQueued;
    int idleSeconds;
    readonly ExtensionWatch extensionWatch = new(ExtensionGraceSeconds);
    int pendingCycle;
    bool cyclePosted;
    bool draining;
    bool drainPosted;
    bool handingOver;

    public TabManager(string? stateDirectory = null)
    {
        this.stateDirectory = stateDirectory ?? DefaultStateDirectory;
        statePath = Path.Combine(this.stateDirectory, "state.json");
        pruneTimer.Tick += (_, _) => Prune();
        dragTimer.Tick += (_, _) => DragTick();
    }

    readonly Dictionary<(HWND Hwnd, bool Zoomed, float Scale), TitleBar> titleBars = [];
    readonly Dictionary<(bool Zoomed, float Scale), TitleBar> lastTitleBars = [];
    readonly Dictionary<(HWND Hwnd, bool Zoomed, float Scale), int> textHeights = [];

    public int TextHeight(HWND hwnd, bool zoomed, float scale) =>
        textHeights.GetValueOrDefault((hwnd, zoomed, scale));

    public void MarkText(HWND hwnd, bool zoomed, float scale, int height) =>
        textHeights[(hwnd, zoomed, scale)] = height;

    public TitleBar? KnownBar(HWND hwnd, bool zoomed, float scale) =>
        titleBars.TryGetValue((hwnd, zoomed, scale), out var bar) ? bar
        : lastTitleBars.TryGetValue((zoomed, scale), out bar) ? bar
        : null;

    public bool RememberBar(HWND hwnd, bool zoomed, float scale, TitleBar bar)
    {
        lastTitleBars[(zoomed, scale)] = bar;
        if (titleBars.TryGetValue((hwnd, zoomed, scale), out var known) && known == bar)
            return false;
        titleBars[(hwnd, zoomed, scale)] = bar;
        return true;
    }

    public void RememberColors(HWND hwnd, bool focused, TitleColors colors)
    {
        if (titleColors.TryGetValue((hwnd, focused), out var known) && known != colors)
            ForgetColors();
        titleColors[(hwnd, focused)] = colors;
        lastTitleColors[focused] = colors;
    }

    public void ThemeChanged()
    {
        ForgetColors();
        textHeights.Clear();
        foreach (var group in groups)
            group.ScheduleMeasure();
    }

    public void SetThemeHints(object host, string executable, ThemeHints hints)
    {
        var known = hosts.GetValueOrDefault(host);
        var latest = themeHints.TryGetValue(executable, out var last) && last == hints;
        hosts[host] = known with { Executable = executable, Hints = hints };
        themeHints[executable] = hints;
        if (!latest)
            SaveState();
        if (known.Hints != hints || !latest)
            RefreshHints();
    }

    internal void LoadState()
    {
        try
        {
            if (
                !File.Exists(statePath)
                || JsonNode.Parse(File.ReadAllText(statePath)) is not JsonObject state
            )
                return;
            if (state["order"] is JsonArray order)
                savedOrder = order
                    .Select(entry => entry?.GetValue<string>())
                    .OfType<string>()
                    .ToList();
            if (state["themeHints"] is JsonObject hints)
            {
                foreach (var (executable, fields) in hints)
                {
                    if (fields?.GetValue<string>() is { } text)
                        themeHints[executable] = ThemeHints.Parse(text);
                }
            }
            // A state file without a "ready" list comes from a helper that gives every installation tabs.
            ready.UnionWith(
                state["ready"] is JsonArray installations
                    ? installations.Select(entry => entry?.GetValue<string>()).OfType<string>()
                    : themeHints.Keys
            );
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or InvalidOperationException
                        or FormatException
            ) { }
    }

    void SaveState()
    {
        var state = new JsonObject
        {
            ["order"] = new JsonArray(
                savedOrder.Select(entry => (JsonNode?)JsonValue.Create(entry)).ToArray()
            ),
            ["themeHints"] = new JsonObject(
                themeHints.Select(entry =>
                    KeyValuePair.Create(
                        entry.Key,
                        (JsonNode?)JsonValue.Create(entry.Value.Format())
                    )
                )
            ),
            ["ready"] = new JsonArray(
                ready.Select(entry => (JsonNode?)JsonValue.Create(entry)).ToArray()
            ),
        };
        try
        {
            Directory.CreateDirectory(stateDirectory);
            var temporary = statePath + ".tmp";
            File.WriteAllText(
                temporary,
                state.ToJsonString(new JsonSerializerOptions { WriteIndented = true })
            );
            File.Move(temporary, statePath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { }
    }

    public void SetHostFolder(object host, string executable, string folder)
    {
        var known = hosts.GetValueOrDefault(host);
        hosts[host] = known with { Executable = executable, Folder = folder.TrimEnd('\\', '/') };
        if (known.Folder != hosts[host].Folder)
            RefreshHints();
    }

    public void SetHostPrompt(object host, string executable, bool prompts)
    {
        var known = hosts.GetValueOrDefault(host);
        hosts[host] = known with { Executable = executable, Prompts = prompts };
    }

    public bool HasTabs(string executable) => ready.Contains(executable);

    /// <summary>
    /// Records whether a window's user settings leave room for tabs.
    /// Profiles of one installation can differ, so it has tabs as long as one of its windows reports that they do.
    /// </summary>
    public void SetHostReady(object host, string executable, bool isReady)
    {
        var known = hosts.GetValueOrDefault(host);
        hosts[host] = known with { Executable = executable, Ready = isReady };
        var hasTabs = hosts.Values.Any(other =>
            other.Ready == true
            && string.Equals(other.Executable, executable, StringComparison.OrdinalIgnoreCase)
        );
        if (!(hasTabs ? ready.Add(executable) : ready.Remove(executable)))
            return;
        SaveState();
        if (hasTabs)
            ShowTabs(executable);
        else
            RemoveTabs(executable);
    }

    /// <summary>
    /// Restores the frames and taskbar buttons of an installation's windows when the extension is uninstalled or disabled.
    /// A window that only disabled the extension for its workspace also reports this, so the tabs stay while another window of the installation is still connected.
    /// </summary>
    public void Uninstalled(string executable)
    {
        var checks = 0;
        var timer = new UiTimer { Interval = UninstallCheckMilliseconds };
        timer.Tick += (_, _) =>
        {
            var gone = !CommandPipe.HasListenerFrom(executable);
            if (!gone && ++checks < UninstallChecks)
                return;
            timer.Dispose();
            if (!gone)
                return;
            if (ready.Remove(executable))
                SaveState();
            RemoveTabs(executable);
        };
        timer.Start();
    }

    void ShowTabs(string executable)
    {
        var members = OpenWindows()
            .Where(hwnd =>
                IsFrom(hwnd, executable) && GroupOf(hwnd) is null && !auxiliary.Contains(hwnd)
            )
            .ToList();
        if (members.Count == 0)
            return;
        var group = groups.FirstOrDefault(each => each.Tabs.Count == 0) ?? CreateGroup();
        group.Load(members);
        WatchTabbedProcesses();
        var foreground = PInvoke.GetForegroundWindow();
        ActivateFirst(group, members, foreground);
        if (group.Contains(foreground))
            focused = group;
    }

    void RemoveTabs(string executable)
    {
        foreach (
            var group in groups
                .Where(group => group.Tabs.Any(hwnd => IsFrom(hwnd, executable)))
                .ToList()
        )
        {
            if (dragGroup == group)
                EndDrag();
            if (focused == group)
                focused = null;
            groups.Remove(group);
            group.Dispose();
        }
    }

    void WatchTabbedProcesses() =>
        transitionHook.WatchOnly(
            groups
                .SelectMany(group => group.Tabs)
                .Select(hwnd => (Win.ProcessId(hwnd), Win.ThreadId(hwnd)))
        );

    static bool IsFrom(HWND hwnd, string executable) =>
        string.Equals(Win.ProcessPath(hwnd), executable, StringComparison.OrdinalIgnoreCase);

    bool IsTabbed(HWND hwnd) => Win.ProcessPath(hwnd) is { } executable && HasTabs(executable);

    static List<HWND> OpenWindows()
    {
        var windows = new List<HWND>();
        var handle = GCHandle.Alloc(windows);
        try
        {
            _ = PInvoke.EnumWindows(&CollectOpenWindow, (LPARAM)GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return windows;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static BOOL CollectOpenWindow(HWND hwnd, LPARAM state)
    {
        try
        {
            var windows = (List<HWND>)GCHandle.FromIntPtr(state.Value).Target!;
            if (PInvoke.IsWindowVisible(hwnd) && Win.IsVsCodeMain(hwnd, includeStashed: true))
                windows.Add(hwnd);
            return true;
        }
        catch (Exception exception)
        {
            UiThread.Fail(exception);
            return false;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void WinEvent(
        HWINEVENTHOOK hook,
        uint evt,
        HWND hwnd,
        int idObject,
        int idChild,
        uint thread,
        uint time
    )
    {
        try
        {
            current?.OnWinEvent(hook, evt, hwnd, idObject, idChild, thread, time);
        }
        catch (Exception exception)
        {
            UiThread.Fail(exception);
        }
    }

    static void ActivateFirst(TabGroup group, List<HWND> members, HWND foreground)
    {
        var shown = members.Where(hwnd => !Win.IsStashed(hwnd)).ToList();
        var pick = shown.Contains(foreground) ? foreground : shown.Concat(members).FirstOrDefault();
        if (pick != default)
            group.Activate(pick, focus: false);
    }

    public void SetHostTitle(object host, TitleFormat format)
    {
        if (titleFormats.TryGetValue(host, out var known) && known == format)
            return;
        titleFormats[host] = format;
        ApplyTitleFormats();
    }

    public void ForgetHost(object host)
    {
        hosts.Remove(host);
        if (titleFormats.Remove(host))
            ApplyTitleFormats();
    }

    void ApplyTitleFormats()
    {
        TitleParser.UseFormats(titleFormats.Values);
        foreach (var group in groups)
            group.Strip.Invalidate();
    }

    public bool WillPrompt(HWND hwnd) => HostOf(hwnd) is { Prompts: true };

    Host? HostOf(HWND hwnd)
    {
        if (
            Win.ProcessPath(hwnd) is not { } executable
            || TitleParser.Folder(Win.Title(hwnd)) is not { } folder
        )
            return null;
        foreach (var host in hosts.Values)
        {
            if (
                string.Equals(host.Executable, executable, StringComparison.OrdinalIgnoreCase)
                && string.Equals(host.Folder, folder, StringComparison.OrdinalIgnoreCase)
            )
                return host;
        }
        return null;
    }

    void RefreshHints()
    {
        foreach (var group in groups)
            group.ShowFocus();
    }

    public ThemeHints Hints(HWND hwnd)
    {
        if (Win.ProcessPath(hwnd) is not { } executable)
            return ThemeHints.Default;
        if (HostOf(hwnd) is { Hints: { } own })
            return own;
        return themeHints.TryGetValue(executable, out var hints) ? hints : ThemeHints.Default;
    }

    void ForgetColors()
    {
        titleColors.Clear();
        lastTitleColors.Clear();
    }

    public TitleColors? Colors(HWND hwnd, bool focused) =>
        titleColors.TryGetValue((hwnd, focused), out var colors) ? colors
        : lastTitleColors.TryGetValue(focused, out colors) ? colors
        : null;

    public Transitions Transitions { get; } = new();

    public WindowQueue Windows { get; } = new();

    public void Start()
    {
        var first = CreateGroup();
        _ = first.Strip.Handle;
        context = SynchronizationContext.Current;
        current = this;
        LoadState();

        var windows = OpenWindows();
        // Parked windows come from a helper that handed over, and only an installation with tabs has any.
        ready.UnionWith(windows.Where(Win.IsStashed).Select(Win.ProcessPath).OfType<string>());
        var installations = new List<(TabGroup Group, List<HWND> Members)>();
        foreach (
            var members in windows
                .Where(IsTabbed)
                .GroupBy(hwnd => Win.ProcessPath(hwnd) ?? "", StringComparer.OrdinalIgnoreCase)
        )
            installations.Add((installations.Count == 0 ? first : CreateGroup(), members.ToList()));
        foreach (var (group, members) in installations)
            group.Load(members);
        WatchTabbedProcesses();

        const uint flags = PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS;
        hooks.Add(
            PInvoke.SetWinEventHook(
                PInvoke.EVENT_SYSTEM_FOREGROUND,
                PInvoke.EVENT_SYSTEM_MINIMIZEEND,
                default(HMODULE),
                &WinEvent,
                0,
                0,
                flags
            )
        );
        hooks.Add(
            PInvoke.SetWinEventHook(
                PInvoke.EVENT_OBJECT_CREATE,
                PInvoke.EVENT_OBJECT_NAMECHANGE,
                default(HMODULE),
                &WinEvent,
                0,
                0,
                flags
            )
        );
        pruneTimer.Start();

        var foreground = PInvoke.GetForegroundWindow();
        foreach (var (group, members) in installations)
            ActivateFirst(group, members, foreground);
        focused = groups.FirstOrDefault(group => group.Contains(foreground)) ?? first;
    }

    public void Cycle(int step)
    {
        pendingCycle += step;
        if (cyclePosted || context is null)
            return;
        cyclePosted = true;
        context.Post(_ => ApplyCycle(), null);
    }

    void ApplyCycle()
    {
        cyclePosted = false;
        var step = pendingCycle;
        pendingCycle = 0;
        if (step != 0)
            (GroupOf(PInvoke.GetForegroundWindow()) ?? focused)?.Cycle(step);
    }

    public void MarkFocused(TabGroup group) => focused = group;

    public void MarkAuxiliary(HWND hwnd) => auxiliary.Add(hwnd);

    public bool ShowsFolder(HWND except, string folder)
    {
        var executable = Win.ProcessPath(except);
        return groups.Any(group =>
            group.Tabs.Any(hwnd =>
                hwnd != except
                && string.Equals(
                    Win.ProcessPath(hwnd),
                    executable,
                    StringComparison.OrdinalIgnoreCase
                )
                && string.Equals(
                    TitleParser.Folder(Win.Title(hwnd)),
                    folder,
                    StringComparison.OrdinalIgnoreCase
                )
            )
        );
    }

    /// <summary>Brings every parked window back and waits until that is done, for when the helper is about to end.</summary>
    public void RestoreAll()
    {
        foreach (var group in groups)
            group.RestoreAll();
        Windows.Dispose();
        Transitions.Dispose();
        Taskbar.Flush();
    }

    public void Dispose()
    {
        if (current == this)
            current = null;
        transitionHook.Dispose();
        foreach (var hook in hooks)
            PInvoke.UnhookWinEvent(hook);
        hooks.Clear();
        EndDrag();
        pruneTimer.Dispose();
        dragTimer.Dispose();
        foreach (var group in groups)
        {
            if (handingOver)
                group.Release();
            else
                group.Dispose();
        }
        groups.Clear();
        Windows.Dispose();
        Transitions.Dispose();
        Taskbar.Flush();
    }

    public void HandOver()
    {
        handingOver = true;
        UiThread.Quit();
    }

    public int Rank(string identity)
    {
        var index = savedOrder.IndexOf(identity);
        return index < 0 ? int.MaxValue : index;
    }

    public void SaveOrder(IEnumerable<string> identities)
    {
        var current = identities.ToList();
        savedOrder = current
            .Concat(savedOrder.Except(current))
            .Distinct()
            .Take(RememberedFolders)
            .ToList();
        SaveState();
    }

    public void BeginDrag(TabGroup group, HWND hwnd, Point grab)
    {
        EndDrag();
        var tab = group.Strip.TabScreenBounds(hwnd);
        if (tab.IsEmpty)
            return;
        dragGroup = group;
        dragWindow = hwnd;
        dragGrab = grab;
        ghost = new TabGhost(
            TitleParser.Label(Win.Title(hwnd)),
            group.Strip.Colors,
            group.Strip.DpiScale,
            tab.Size
        );
        dragTimer.Start();
    }

    TabGroup? GroupOf(HWND hwnd) => groups.FirstOrDefault(group => group.Contains(hwnd));

    TabGroup Target(HWND hwnd) =>
        focused is not null && groups.Contains(focused) && focused.Accepts(hwnd)
            ? focused
            : groups.FirstOrDefault(group => group.Accepts(hwnd)) ?? CreateGroup();

    TabGroup CreateGroup()
    {
        var group = new TabGroup(this);
        groups.Add(group);
        return group;
    }

    void DropIfEmpty(TabGroup group)
    {
        if (group.Tabs.Count > 0 || !groups.Remove(group))
            return;
        if (focused == group)
            focused = null;
        group.Dispose();
    }

    void OnWinEvent(
        HWINEVENTHOOK hook,
        uint evt,
        HWND hwnd,
        int idObject,
        int idChild,
        uint thread,
        uint time
    )
    {
        if (idObject != (int)OBJECT_IDENTIFIER.OBJID_WINDOW || idChild != 0 || hwnd == default)
            return;

        if (evt == PInvoke.EVENT_OBJECT_CREATE)
        {
            if (
                groups.Any(group => group.Tabs.Count > 0)
                && Win.IsVsCodeFrame(hwnd)
                && IsTabbed(hwnd)
            )
                Transitions.Hold(hwnd, NewWindowQuietMilliseconds);
            return;
        }

        switch (evt)
        {
            case PInvoke.EVENT_SYSTEM_FOREGROUND:
                break;
            case PInvoke.EVENT_OBJECT_SHOW:
                if (GroupOf(hwnd) is not null)
                    return;
                break;
            case PInvoke.EVENT_SYSTEM_MOVESIZESTART:
            case PInvoke.EVENT_SYSTEM_MINIMIZESTART:
            case PInvoke.EVENT_SYSTEM_MINIMIZEEND:
            case PInvoke.EVENT_OBJECT_DESTROY:
            case PInvoke.EVENT_OBJECT_HIDE:
            case PInvoke.EVENT_OBJECT_LOCATIONCHANGE:
            case PInvoke.EVENT_OBJECT_NAMECHANGE:
                if (GroupOf(hwnd) is null)
                    return;
                break;
            default:
                return;
        }

        if (pending.Count > 0 && lastQueued == (evt, hwnd))
            return;
        lastQueued = (evt, hwnd);
        pending.Enqueue(lastQueued);

        if (!drainPosted && context is not null)
        {
            drainPosted = true;
            context.Post(_ => Drain(), null);
        }
    }

    void Drain()
    {
        drainPosted = false;
        if (draining)
            return;
        draining = true;
        try
        {
            while (pending.TryDequeue(out var item))
                Handle(item.Event, item.Hwnd);
        }
        finally
        {
            draining = false;
        }
    }

    void Handle(uint evt, HWND hwnd)
    {
        var group = GroupOf(hwnd);
        switch (evt)
        {
            case PInvoke.EVENT_SYSTEM_FOREGROUND:
                if (PInvoke.GetForegroundWindow() != hwnd)
                    return;
                if (group is not null)
                {
                    focused = group;
                    group.OnForeground(hwnd);
                }
                else if (
                    PInvoke.GetWindow(hwnd, GET_WINDOW_CMD.GW_OWNER) is var owner
                    && owner != default
                    && GroupOf(owner) is { } ownerGroup
                    && ownerGroup.Active != owner
                )
                {
                    focused = ownerGroup;
                    ownerGroup.OnOwnedForeground(owner, hwnd);
                }
                else if (Win.IsVsCodeMain(hwnd) && IsTabbed(hwnd) && !auxiliary.Contains(hwnd))
                {
                    focused = Target(hwnd);
                    focused.Activate(hwnd, focus: false);
                }
                else
                {
                    foreach (var each in groups)
                        each.ScheduleMeasure();
                }
                foreach (var each in groups)
                    each.FollowFocus();
                break;

            case PInvoke.EVENT_OBJECT_SHOW:
                if (
                    group is null
                    && PInvoke.IsWindowVisible(hwnd)
                    && Win.IsVsCodeMain(hwnd)
                    && IsTabbed(hwnd)
                    && !auxiliary.Contains(hwnd)
                )
                    Target(hwnd).Activate(hwnd, focus: true);
                break;

            case PInvoke.EVENT_OBJECT_HIDE:
                if (group is not null && !PInvoke.IsWindowVisible(hwnd))
                    group.OnHidden(hwnd);
                break;

            case PInvoke.EVENT_OBJECT_DESTROY:
                if (group is not null)
                {
                    group.Remove(hwnd);
                    DropIfEmpty(group);
                }
                break;

            case PInvoke.EVENT_SYSTEM_MOVESIZESTART:
                group?.OnMoveSizeStart();
                break;

            case PInvoke.EVENT_OBJECT_LOCATIONCHANGE:
                group?.OnLocationChange(hwnd);
                break;

            case PInvoke.EVENT_SYSTEM_MINIMIZESTART:
            case PInvoke.EVENT_SYSTEM_MINIMIZEEND:
                group?.OnMinimize(hwnd);
                break;

            case PInvoke.EVENT_OBJECT_NAMECHANGE:
                group?.OnNameChange(hwnd);
                break;
        }
    }

    void Prune()
    {
        foreach (var group in groups.ToList())
        {
            foreach (var hwnd in group.Tabs.Where(hwnd => !PInvoke.IsWindow(hwnd)).ToList())
                group.Remove(hwnd);
            DropIfEmpty(group);
        }
        foreach (var key in titleColors.Keys.Where(key => !PInvoke.IsWindow(key.Hwnd)).ToList())
            titleColors.Remove(key);
        auxiliary.RemoveWhere(hwnd => !PInvoke.IsWindow(hwnd));
        WatchTabbedProcesses();
        Win.ForgetExitedProcesses();
        foreach (var key in titleBars.Keys.Where(key => !PInvoke.IsWindow(key.Hwnd)).ToList())
            titleBars.Remove(key);
        foreach (var key in textHeights.Keys.Where(key => !PInvoke.IsWindow(key.Hwnd)).ToList())
            textHeights.Remove(key);

        idleSeconds = groups.Sum(group => group.Tabs.Count) == 0 ? idleSeconds + 1 : 0;
        if (idleSeconds >= IdleSecondsBeforeExit || extensionWatch.Gone(CommandPipe.HasListeners))
            UiThread.Quit();
    }

    void DragTick()
    {
        if (
            dragGroup is null
            || !groups.Contains(dragGroup)
            || !dragGroup.Contains(dragWindow)
            || !PInvoke.IsWindow(dragWindow)
            || KeyDown((int)VIRTUAL_KEY.VK_ESCAPE)
        )
        {
            EndDrag();
            return;
        }

        PInvoke.GetCursorPos(out var cursor);
        if (
            !KeyDown(
                PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_SWAPBUTTON) != 0
                    ? (int)VIRTUAL_KEY.VK_RBUTTON
                    : (int)VIRTUAL_KEY.VK_LBUTTON
            )
        )
        {
            Drop(dragGroup, cursor);
            EndDrag();
            return;
        }

        if (InTabBar(dragGroup, cursor))
        {
            ShowDropTarget(null, -1);
            ghost?.HideGhost();
            dragGroup.MoveTo(dragWindow, dragGroup.Strip.IndexAtScreen(cursor.X, insert: false));
            return;
        }

        var target = DropTargetAt(dragGroup, cursor);
        ShowDropTarget(target, target?.Strip.IndexAtScreen(cursor.X, insert: true) ?? -1);
        ghost?.MoveTo(new Point(cursor.X - dragGrab.X, cursor.Y - dragGrab.Y));
    }

    void Drop(TabGroup source, Point cursor)
    {
        if (InTabBar(source, cursor))
            return;

        var target = DropTargetAt(source, cursor);
        if (target is null)
        {
            Detach(source, cursor);
            return;
        }

        var index = target.Strip.IndexAtScreen(cursor.X, insert: true);
        source.Release(dragWindow);
        DropIfEmpty(source);
        target.Insert(dragWindow, index);
        focused = target;
    }

    void EndDrag()
    {
        dragTimer.Stop();
        ShowDropTarget(null, -1);
        ghost?.Dispose();
        ghost = null;
        dragGroup = null;
        dragWindow = default;
    }

    static bool KeyDown(int key) => (PInvoke.GetAsyncKeyState(key) & 0x8000) != 0;

    bool InTabBar(TabGroup group, Point cursor)
    {
        var strip = group.Strip.ScreenBounds;
        if (strip.IsEmpty)
            return false;
        var window = Win.VisibleBounds(dragWindow);
        var reach = strip.Height / 2;
        return Rectangle
            .FromLTRB(window.Left, strip.Top - reach, window.Right, strip.Bottom + reach)
            .Contains(cursor);
    }

    TabGroup? DropTargetAt(TabGroup source, Point cursor) =>
        groups.FirstOrDefault(other =>
            other != source && other.AcceptsDrop(cursor) && other.Accepts(dragWindow)
        );

    void ShowDropTarget(TabGroup? target, int index)
    {
        if (dropTarget is not null && dropTarget != target && groups.Contains(dropTarget))
            dropTarget.Strip.SetDropIndex(-1);
        dropTarget = target;
        target?.Strip.SetDropIndex(index);
    }

    void Detach(TabGroup source, Point cursor)
    {
        var scale = Win.Scale(dragWindow);
        var bar = source.Bar(dragWindow, zoomed: false, scale);
        var grabX =
            bar.LeftInset + Dip(4, scale) + Math.Clamp(dragGrab.X, 0, Dip(GrabLimitDip, scale));
        var grabY = bar.Top + bar.Height / 2;
        var size = source.RestoredSize(dragWindow);
        var bounds = new Rectangle(cursor.X - grabX, cursor.Y - grabY, size.Width, size.Height);

        var target = source.Tabs.Count > 1 ? CreateGroup() : source;
        if (target != source)
            source.Release(dragWindow);
        target.Float(dragWindow, bounds);
        focused = target;
    }

    static int Dip(int value, float scale) => (int)Math.Round(value * scale);

    readonly record struct Host(
        string? Executable,
        string? Folder,
        ThemeHints? Hints,
        bool Prompts,
        bool? Ready
    );
}
