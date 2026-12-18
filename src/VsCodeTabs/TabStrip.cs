using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs;

internal sealed unsafe class TabStrip : Win32Window, IAnimated
{
    const int AppIconSlotDip = 35;
    const int AppIconDip = 16;
    const int InsertMilliseconds = 220;
    const int ShimmerCycleMilliseconds = 1500;
    const int FadeOutMilliseconds = 167;
    const double StaticLoadingOpacity = 0.6;
    const int CardGraceMilliseconds = 300;

    readonly TabGroup group;
    readonly TabHover card = new();
    readonly UiTimer cardTimer = new();
    readonly Canvas canvas = new(transparent: false);
    readonly List<(HWND Hwnd, Rectangle Tab, Rectangle Close, TabLabel Label)> layout = [];
    Palette palette = Palette.From(
        Color.FromArgb(0x18, 0x18, 0x18),
        Color.Empty,
        Color.Empty,
        ThemeHints.Default
    );
    int hoverDelay = ThemeHints.Default.HoverDelay;
    int tabGap = ThemeHints.Default.TabGap;
    ThemeHints checkedHints = ThemeHints.Default;
    bool hintsMatch = true;
    HWND cardTab;
    HWND cardBlocked;
    long cardHiddenAt = long.MinValue / 2;
    Rectangle plus;
    float scale = 1f;
    int hoverIndex = -1;
    bool hoverClose;
    bool hoverPlus;
    int dragIndex = -1;
    Point dragOrigin;
    bool dragging;
    int dropIndex = -1;
    readonly UiTimer pollTimer = new() { Interval = 30 };
    bool trackingLeave;
    bool passThrough;
    HWND owner;
    Rectangle placed;
    int iconArea;
    int topInset;
    bool motion = true;
    readonly Dictionary<HWND, long> loadingSeen = [];
    readonly Dictionary<HWND, (long Start, long FadeSince)> fades = [];

    public TabStrip(TabGroup group)
        : base(
            WINDOW_EX_STYLE.WS_EX_NOACTIVATE
                | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
                | WINDOW_EX_STYLE.WS_EX_LAYERED,
            WINDOW_STYLE.WS_POPUP,
            "Window Tabs"
        )
    {
        this.group = group;
        pollTimer.Tick += (_, _) =>
        {
            Recover();
            StayOnTop();
            UpdatePassThrough();
            UpdateAnimation();
        };
        pollTimer.Start();
        cardTimer.Tick += (_, _) => ShowCard();
    }

    public void OnFrame()
    {
        if (IsDisposed)
        {
            FrameClock.Unsubscribe(this);
            return;
        }
        UpdateAnimation();
        Invalidate();
        Update();
        UpdatePassThrough();
    }

    void UpdateAnimation()
    {
        var now = FrameClock.Now;
        BOOL enabled;
        motion =
            !PInvoke.SystemParametersInfo(
                SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETCLIENTAREAANIMATION,
                0,
                &enabled,
                0
            ) || enabled;
        foreach (var (hwnd, start) in loadingSeen)
        {
            if (!group.IsLoading(hwnd))
                fades[hwnd] = (start, now);
        }
        loadingSeen.Clear();
        foreach (var hwnd in group.LoadingTabs)
            loadingSeen[hwnd] = group.LoadingSince(hwnd);
        foreach (
            var hwnd in fades
                .Where(fade => now - fade.Value.FadeSince >= FadeOutMilliseconds)
                .Select(fade => fade.Key)
                .ToList()
        )
            fades.Remove(hwnd);
        var animating = group.PendingCount > 0 || loadingSeen.Count > 0 || fades.Count > 0;
        if (animating && motion && IsHandleCreated && PInvoke.IsWindowVisible(Handle))
            FrameClock.Subscribe(this);
        else
            FrameClock.Unsubscribe(this);
    }

    double InsertProgress(HWND hwnd)
    {
        if (!motion || !group.IsLoading(hwnd))
            return 1;
        var elapsed = Math.Clamp(
            (FrameClock.Now - group.LoadingSince(hwnd)) / (double)InsertMilliseconds,
            0,
            1
        );
        return CubicBezier(elapsed, 0.4, 0, 0.2, 1);
    }

    double ShimmerIntensity(HWND hwnd, long now)
    {
        if (!motion)
            return 0;
        if (group.IsLoading(hwnd))
            return 1;
        if (fades.TryGetValue(hwnd, out var fade))
            return 1 - Math.Clamp((now - fade.FadeSince) / (double)FadeOutMilliseconds, 0, 1);
        return 0;
    }

    long ShimmerStart(HWND hwnd) =>
        group.IsLoading(hwnd) ? group.LoadingSince(hwnd)
        : fades.TryGetValue(hwnd, out var fade) ? fade.Start
        : 0;

    protected override void OnHandleCreated()
    {
        passThrough = false;
        ResetLayering();
    }

    public Palette Colors => palette;

    public float DpiScale => scale;

    public Rectangle ScreenBounds
    {
        get
        {
            if (!PInvoke.IsWindowVisible(Handle))
                return Rectangle.Empty;
            _ = PInvoke.GetWindowRect(Handle, out var rect);
            return rect;
        }
    }

    public Rectangle TabAreaScreenBounds
    {
        get
        {
            var bounds = ScreenBounds;
            return bounds.IsEmpty
                ? bounds
                : Rectangle.FromLTRB(
                    bounds.Left + TabStart,
                    bounds.Top,
                    bounds.Right,
                    bounds.Bottom
                );
        }
    }

    int TabStart
    {
        get
        {
            var margin = (S(AppIconSlotDip) - S(AppIconDip)) / 2;
            return margin + S(AppIconDip) + margin;
        }
    }

    public void Attach(HWND parent)
    {
        var handle = Handle;
        if (parent == owner && PInvoke.GetParent(handle) == parent)
            return;
        owner = parent;
        var current = PInvoke.GetParent(handle);
        var wasTopLevel = current == default || current == PInvoke.GetDesktopWindow();
        var style = Win.Style(handle);
        style =
            (style & ~(long)WINDOW_STYLE.WS_POPUP)
            | (long)WINDOW_STYLE.WS_CHILD
            | (long)WINDOW_STYLE.WS_CLIPSIBLINGS;
        Win.SetStyle(handle, style);
        PInvoke.SetParent(handle, parent);
        if (wasTopLevel)
            ResetLayering();
    }

    void ResetLayering()
    {
        var exStyle = Win.ExStyle(Handle);
        Win.SetExStyle(Handle, exStyle & ~(long)WINDOW_EX_STYLE.WS_EX_LAYERED);
        Win.SetExStyle(Handle, exStyle | (long)WINDOW_EX_STYLE.WS_EX_LAYERED);
        _ = PInvoke.SetLayeredWindowAttributes(
            Handle,
            default,
            255,
            LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA
        );
    }

    public HWND AttachedTo => owner;

    public void Mirror(TabStrip source, HWND parent, TitleBar from, TitleBar to, float newScale)
    {
        SetScale(newScale);
        iconArea = source.iconArea + to.LeftInset - from.LeftInset;
        topInset = source.topInset;
        placed = source.placed;
        hoverDelay = source.hoverDelay;
        tabGap = source.tabGap;
        palette = source.palette;
        Attach(parent);
        _ = PInvoke.GetWindowRect(source.Handle, out var rect);
        Rectangle bounds = rect;
        var origin = bounds.Location;
        PInvoke.ScreenToClient(source.owner, ref origin);
        var width = Math.Max(0, bounds.Width - to.RightInset + from.RightInset);
        var height = Math.Max(0, bounds.Height + to.Height - from.Height);
        PInvoke.SetWindowPos(
            Handle,
            HWND.HWND_TOP,
            origin.X,
            origin.Y + to.Top - from.Top,
            width,
            height,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
        );
        Invalidate();
        Update();
        UpdatePassThrough();
    }

    void SetScale(float newScale)
    {
        if (Math.Abs(newScale - scale) <= 0.001f)
            return;
        scale = newScale;
    }

    public void Place(Rectangle bounds, float newScale, int newIconArea, int newTopInset)
    {
        iconArea = newIconArea;
        topInset = newTopInset;
        SetScale(newScale);
        placed = bounds;
        if (owner != default)
            Attach(owner);
        var origin = bounds.Location;
        PInvoke.ScreenToClient(owner, ref origin);
        PInvoke.SetWindowPos(
            Handle,
            HWND.HWND_TOP,
            origin.X,
            origin.Y,
            bounds.Width,
            bounds.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW
        );
        Invalidate();
        Update();
        UpdatePassThrough();
    }

    void Recover()
    {
        if (owner == default)
            return;
        if (!PInvoke.IsWindow(owner))
        {
            if (IsHandleCreated)
                HideStrip();
            return;
        }
        if (IsHandleCreated && PInvoke.GetParent(Handle) == owner)
            return;
        Place(placed, scale, iconArea, topInset);
    }

    public void HideStrip()
    {
        hoverIndex = -1;
        hoverClose = false;
        hoverPlus = false;
        dropIndex = -1;
        HideCard();
        if (PInvoke.IsWindowVisible(Handle))
            PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_HIDE);
    }

    public void ApplyTheme(TitleColors colors, ThemeHints hints, bool focused)
    {
        hoverDelay = hints.HoverDelay;
        if (focused)
            hintsMatch = hints.Matches(colors.Background);
        else if (hints != checkedHints)
            hintsMatch = true;
        checkedHints = hints;
        var next = Palette.From(
            colors.Background,
            colors.Foreground,
            colors.Edge,
            hintsMatch ? hints : hints.WithoutColors()
        );
        if (next == palette && hints.TabGap == tabGap)
            return;
        palette = next;
        tabGap = hints.TabGap;
        Invalidate();
    }

    enum MouseButton
    {
        None,
        Left,
        Right,
        Middle,
    }

    protected override LRESULT WndProc(uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case PInvoke.WM_MOUSEACTIVATE:
                return (LRESULT)(nint)PInvoke.MA_NOACTIVATE;
            case PInvoke.WM_ERASEBKGND:
                return (LRESULT)1;
            case PInvoke.WM_PAINT:
                PAINTSTRUCT paint;
                var hdc = PInvoke.BeginPaint(Handle, &paint);
                try
                {
                    Paint(hdc);
                }
                finally
                {
                    _ = PInvoke.EndPaint(Handle, &paint);
                }
                return default;
            case PInvoke.WM_LBUTTONDOWN or PInvoke.WM_LBUTTONDBLCLK:
                Press(MouseButton.Left, lParam);
                return default;
            case PInvoke.WM_RBUTTONDOWN or PInvoke.WM_RBUTTONDBLCLK:
                Press(MouseButton.Right, lParam);
                return default;
            case PInvoke.WM_MBUTTONDOWN or PInvoke.WM_MBUTTONDBLCLK:
                Press(MouseButton.Middle, lParam);
                return default;
            case PInvoke.WM_LBUTTONUP:
                Release(MouseButton.Left, lParam);
                return default;
            case PInvoke.WM_RBUTTONUP:
                Release(MouseButton.Right, lParam);
                return default;
            case PInvoke.WM_MBUTTONUP:
                Release(MouseButton.Middle, lParam);
                return default;
            case PInvoke.WM_MOUSEMOVE:
                TrackLeave();
                OnMouseMove(Held(wParam), Location(lParam));
                return default;
            case PInvoke.WM_MOUSELEAVE:
                trackingLeave = false;
                OnMouseLeave();
                return default;
        }
        return base.WndProc(message, wParam, lParam);
    }

    void Press(MouseButton button, LPARAM lParam)
    {
        _ = PInvoke.SetCapture(Handle);
        OnMouseDown(button, Location(lParam));
    }

    void Release(MouseButton button, LPARAM lParam)
    {
        _ = PInvoke.ReleaseCapture();
        OnMouseUp(button, Location(lParam));
    }

    void TrackLeave()
    {
        if (trackingLeave)
            return;
        var track = new TRACKMOUSEEVENT
        {
            cbSize = (uint)sizeof(TRACKMOUSEEVENT),
            dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE,
            hwndTrack = Handle,
        };
        trackingLeave = PInvoke.TrackMouseEvent(ref track);
    }

    static Point Location(LPARAM lParam) =>
        new((short)(lParam.Value & 0xFFFF), (short)((lParam.Value >> 16) & 0xFFFF));

    static MouseButton Held(WPARAM wParam)
    {
        const nuint Left = 0x0001;
        const nuint Right = 0x0002;
        const nuint Middle = 0x0010;
        const nuint Extra = 0x0060;
        return (wParam.Value & (Left | Right | Middle | Extra)) switch
        {
            0 => MouseButton.None,
            Left => MouseButton.Left,
            Right => MouseButton.Right,
            Middle => MouseButton.Middle,
            _ => (MouseButton)(-1),
        };
    }

    static bool AnyMouseButtonDown()
    {
        foreach (
            var key in new[]
            {
                VIRTUAL_KEY.VK_LBUTTON,
                VIRTUAL_KEY.VK_RBUTTON,
                VIRTUAL_KEY.VK_MBUTTON,
                VIRTUAL_KEY.VK_XBUTTON1,
                VIRTUAL_KEY.VK_XBUTTON2,
            }
        )
            if (PInvoke.GetKeyState((int)key) < 0)
                return true;
        return false;
    }

    void Paint(HDC hdc)
    {
        UpdateAnimation();
        Arrange();
        var now = FrameClock.Now;
        canvas.Begin(hdc, ClientSize);
        canvas.Clear(palette.Background);
        DrawAppIcon();

        bool IsActive(int index) =>
            group.PendingCount > 0
                ? layout[index].Hwnd == TabGroup.Placeholder(group.PendingCount - 1)
                : layout[index].Hwnd == group.Active;
        bool IsHovered(int index) =>
            index == hoverIndex && !TabGroup.IsPlaceholder(layout[index].Hwnd);
        bool IsHighlighted(int index) => IsActive(index) || IsHovered(index);

        for (var i = 0; i + 1 < layout.Count; i++)
        {
            if (IsHighlighted(i) || IsHighlighted(i + 1))
                continue;
            var x = (layout[i].Tab.Right + layout[i + 1].Tab.Left) / 2;
            var height = S(16);
            var tab = layout[i].Tab;
            canvas.FillRectangle(
                new RectangleF(x, tab.Top + (tab.Height - height) / 2, Math.Max(1, S(1)), height),
                palette.Separator
            );
        }

        var runs = new List<TextRun>(layout.Count * 2);
        for (var i = 0; i < layout.Count; i++)
        {
            var (hwnd, tab, close, label) = layout[i];
            var isPlaceholder = TabGroup.IsPlaceholder(hwnd);
            var isActive = IsActive(i);
            var isHovered = IsHovered(i);
            var opacity =
                !motion && group.IsLoading(hwnd) ? StaticLoadingOpacity : InsertProgress(hwnd);
            Color Fade(Color color) =>
                opacity >= 1.0 ? color : Blend(color, palette.Background, opacity);

            if (isActive)
                FillRounded(
                    Fade(palette.ActiveBackground),
                    tab,
                    palette.ActiveOutline.IsEmpty ? default : Fade(palette.ActiveOutline)
                );
            else if (isHovered)
                FillRounded(Fade(palette.HoverBackground), tab);
            DrawShimmer(
                tab,
                ShimmerIntensity(hwnd, now),
                now - ShimmerStart(hwnd) - InsertMilliseconds
            );

            var textRight = isActive || isHovered ? close.Left - S(4) : tab.Right - S(10);
            var nameBounds = Rectangle.FromLTRB(tab.Left + S(10), tab.Top, textRight, tab.Bottom);
            var nameSize = LabelText.NameSize(scale);
            var nameColor =
                isActive ? palette.ActiveText
                : isHovered ? palette.HoverText
                : palette.InactiveText;
            var fill =
                isActive ? palette.ActiveBackground
                : isHovered ? palette.HoverBackground
                : palette.Background;
            runs.Add(new TextRun(label.Name, nameSize, nameBounds, Fade(nameColor)));

            if (label.Detail.Length > 0)
            {
                var nameWidth = LabelText.Width(label.Name, nameSize);
                var detailBounds = Rectangle.FromLTRB(
                    nameBounds.Left + nameWidth + S(6),
                    tab.Top,
                    textRight,
                    tab.Bottom
                );
                if (detailBounds.Width > S(12))
                    runs.Add(
                        new TextRun(
                            label.Detail,
                            LabelText.DetailSize(scale),
                            detailBounds,
                            Fade(Palette.Detail(nameColor, fill))
                        )
                    );
            }

            if ((isActive || isHovered) && !isPlaceholder)
            {
                if (isHovered && hoverClose)
                    FillRounded(isActive ? palette.ButtonHover : palette.HoverButton, close);
                DrawGlyph(close, Fade(nameColor), cross: true);
            }
        }

        if (hoverPlus)
            FillRounded(palette.IconHover, plus);
        DrawGlyph(plus, palette.Icon, cross: false);
        canvas.DrawText(runs);

        if (dropIndex >= 0 && layout.Count > 0)
        {
            var edge =
                dropIndex < layout.Count
                    ? layout[dropIndex].Tab.Left - S(1)
                    : layout[^1].Tab.Right + S(1);
            var tab = layout[0].Tab;
            canvas.FillRectangle(
                new RectangleF(edge - S(1), tab.Top, Math.Max(2, S(2)), tab.Height),
                palette.ActiveText
            );
        }
        canvas.End();
    }

    public void SetDropIndex(int index)
    {
        if (index == dropIndex)
            return;
        dropIndex = index;
        Invalidate();
    }

    public Rectangle TabScreenBounds(HWND hwnd)
    {
        Arrange();
        var index = layout.FindIndex(entry => entry.Hwnd == hwnd);
        if (index < 0)
            return Rectangle.Empty;
        var tab = layout[index].Tab;
        var origin = ScreenBounds.Location;
        return new Rectangle(origin.X + tab.X, origin.Y + tab.Y, tab.Width, tab.Height);
    }

    void OnMouseDown(MouseButton button, Point location)
    {
        HideCard();
        Arrange();
        var pressed = IndexAt(location);
        cardBlocked = pressed >= 0 ? layout[pressed].Hwnd : default;
        if (button != MouseButton.Left)
            return;
        var index = IndexAt(location);
        if (
            index < 0
            || TabGroup.IsPlaceholder(layout[index].Hwnd)
            || layout[index].Close.Contains(location)
        )
            return;

        dragIndex = index;
        dragOrigin = location;
        dragging = false;
        group.Switch(layout[index].Hwnd);
    }

    void OnMouseMove(MouseButton button, Point location)
    {
        Arrange();
        if (dragIndex >= 0 && button == MouseButton.Left)
        {
            if (
                !dragging
                && dragIndex < layout.Count
                && (
                    Math.Abs(location.X - dragOrigin.X) > S(4)
                    || Math.Abs(location.Y - dragOrigin.Y) > S(4)
                )
            )
            {
                dragging = true;
                var tab = layout[dragIndex].Tab;
                group.BeginDrag(
                    layout[dragIndex].Hwnd,
                    new Point(dragOrigin.X - tab.Left, dragOrigin.Y - tab.Top)
                );
            }
            return;
        }

        var hovered = IndexAt(location);
        var overClose = hovered >= 0 && layout[hovered].Close.Contains(location);
        var overPlus = plus.Contains(location);
        if (hovered != hoverIndex || overClose != hoverClose || overPlus != hoverPlus)
        {
            hoverIndex = hovered;
            hoverClose = overClose;
            hoverPlus = overPlus;
            Invalidate();
        }

        UpdateCard(
            hovered >= 0 && !TabGroup.IsPlaceholder(layout[hovered].Hwnd)
                ? layout[hovered].Hwnd
                : default
        );
    }

    void UpdateCard(HWND hwnd)
    {
        if (hwnd != default && hwnd == cardBlocked)
            return;
        cardBlocked = default;
        if (hwnd == cardTab)
            return;
        var recent = card.Showing || Environment.TickCount64 - cardHiddenAt < CardGraceMilliseconds;
        HideCard();
        cardTab = hwnd;
        if (hwnd == default)
            return;
        if (recent)
        {
            ShowCard();
            return;
        }
        cardTimer.Interval = Math.Max(1, hoverDelay);
        cardTimer.Start();
    }

    void ShowCard()
    {
        cardTimer.Stop();
        Arrange();
        var index = layout.FindIndex(entry => entry.Hwnd == cardTab);
        var bounds = ScreenBounds;
        if (index < 0 || dragIndex >= 0 || bounds.IsEmpty)
            return;
        var text = TitleParser.Identity(Win.Title(cardTab));
        if (text.Length == 0)
            return;
        var tab = layout[index].Tab;
        card.ShowBelow(
            new Rectangle(bounds.X + tab.X, bounds.Y + tab.Y, tab.Width, tab.Height),
            text,
            palette,
            scale
        );
    }

    void HideCard()
    {
        cardTimer.Stop();
        cardTab = default;
        if (!card.Showing)
            return;
        card.HideCard();
        cardHiddenAt = Environment.TickCount64;
    }

    void OnMouseUp(MouseButton button, Point location)
    {
        Arrange();
        var index = IndexAt(location);
        if (index >= 0 && TabGroup.IsPlaceholder(layout[index].Hwnd))
            index = -1;
        if (button == MouseButton.Left && !dragging)
        {
            if (index >= 0 && layout[index].Close.Contains(location))
                group.Close(layout[index].Hwnd);
            else if (plus.Contains(location))
                group.NewTab();
        }
        else if (button == MouseButton.Middle && index >= 0)
        {
            group.Close(layout[index].Hwnd);
        }
        dragIndex = -1;
        dragging = false;
    }

    void OnMouseLeave()
    {
        hoverIndex = -1;
        hoverClose = false;
        hoverPlus = false;
        HideCard();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            FrameClock.Unsubscribe(this);
            cardTimer.Dispose();
            card.Dispose();
            pollTimer.Dispose();
            canvas.Dispose();
        }
        base.Dispose(disposing);
    }

    void StayOnTop()
    {
        if (owner == default || !PInvoke.IsWindowVisible(Handle))
            return;
        var above = PInvoke.GetWindow(Handle, GET_WINDOW_CMD.GW_HWNDPREV);
        while (above != default && !PInvoke.IsWindowVisible(above))
            above = PInvoke.GetWindow(above, GET_WINDOW_CMD.GW_HWNDPREV);
        if (above != default)
            PInvoke.SetWindowPos(
                Handle,
                HWND.HWND_TOP,
                0,
                0,
                0,
                0,
                SET_WINDOW_POS_FLAGS.SWP_NOMOVE
                    | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
                    | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
            );
    }

    void UpdatePassThrough()
    {
        if (!PInvoke.IsWindowVisible(Handle) || AnyMouseButtonDown())
            return;
        PInvoke.GetCursorPos(out var cursor);
        var bounds = ScreenBounds;
        if (!bounds.Contains(cursor))
            return;
        Arrange();
        var point = new Point(cursor.X - bounds.X, cursor.Y - bounds.Y);
        SetPassThrough(IndexAt(point) < 0 && !plus.Contains(point));
    }

    void SetPassThrough(bool value)
    {
        if (value == passThrough)
            return;
        passThrough = value;
        var style = Win.ExStyle(Handle);
        style = value
            ? style | (long)WINDOW_EX_STYLE.WS_EX_TRANSPARENT
            : style & ~(long)WINDOW_EX_STYLE.WS_EX_TRANSPARENT;
        Win.SetExStyle(Handle, style);
    }

    void Arrange()
    {
        layout.Clear();
        var tabs =
            group.PendingCount > 0
                ? group
                    .Tabs.Concat(
                        Enumerable.Range(0, group.PendingCount).Select(TabGroup.Placeholder)
                    )
                    .ToList()
                : group.Tabs;
        var area = ClientSize.Height - topInset;
        var height = Math.Min(S(24), area - S(4));
        if ((area - height) % 2 != 0)
            height--;
        var top = topInset + (area - height) / 2;
        var gap = S(tabGap);
        var closeSize = S(18);
        var plusSize = S(22);
        var labels = tabs.Select(hwnd =>
                TitleParser.Label(
                    TabGroup.IsPlaceholder(hwnd) ? "Visual Studio Code" : Win.Title(hwnd)
                )
            )
            .ToList();
        var widths = labels.Select(TabWidth).ToList();

        var x = TabStart;
        var available = Math.Max(0, ClientSize.Width - x - plusSize - S(8) - gap * tabs.Count);
        if (widths.Count > 0 && widths.Sum() > available)
            widths = Enumerable.Repeat(available / widths.Count, widths.Count).ToList();

        for (var i = 0; i < tabs.Count; i++)
        {
            var progress = InsertProgress(tabs[i]);
            var width = (int)Math.Round(widths[i] * progress);
            var tab = new Rectangle(x, top, width, height);
            var close = new Rectangle(
                tab.Right - closeSize - S(3),
                top + (height - closeSize) / 2,
                closeSize,
                closeSize
            );
            layout.Add((tabs[i], tab, close, labels[i]));
            x += width + (int)Math.Round(gap * progress);
        }

        plus = new Rectangle(x + S(4), top + (height - plusSize) / 2, plusSize, plusSize);
    }

    void DrawAppIcon()
    {
        var size = S(AppIconDip);
        if (iconArea < size || owner == default || Win.ProcessPath(owner) is not { } path)
            return;
        canvas.DrawIcon(path, (S(AppIconSlotDip) - size) / 2, (ClientSize.Height - size) / 2, size);
    }

    int TabWidth(TabLabel label) =>
        Math.Clamp(PreferredWidth(label) + S(18) + S(18), S(110), S(320));

    int PreferredWidth(TabLabel label)
    {
        var width = LabelText.Width(label.Name, LabelText.NameSize(scale));
        if (label.Detail.Length > 0)
            width += S(6) + LabelText.Width(label.Detail, LabelText.DetailSize(scale));
        return width;
    }

    int IndexAt(Point point) => layout.FindIndex(entry => entry.Tab.Contains(point));

    public int IndexAtScreen(int screenX, bool insert)
    {
        Arrange();
        var x = screenX - ScreenBounds.Left;
        var index = layout.FindIndex(entry =>
            x < (insert ? entry.Tab.Left + entry.Tab.Width / 2 : entry.Tab.Right)
        );
        if (index >= 0)
            return index;
        return insert ? layout.Count : Math.Max(0, layout.Count - 1);
    }

    void FillRounded(Color color, Rectangle bounds, Color border = default)
    {
        if (bounds.Width <= 1 || bounds.Height <= 1)
            return;
        var outline = border.IsEmpty
            ? bounds
            : new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        canvas.FillRoundedRectangle(outline, S(5), color);
        if (!border.IsEmpty)
            canvas.DrawRoundedRectangle(outline, S(5), border, Math.Max(1f, MathF.Floor(scale)));
    }

    void DrawShimmer(Rectangle tab, double intensity, long elapsed)
    {
        var inset = Math.Max(1, S(1));
        var inner = Rectangle.Inflate(tab, -inset, -inset);
        if (intensity <= 0 || elapsed < 0 || inner.Width <= 0 || inner.Height <= 0)
            return;
        var phase = elapsed % ShimmerCycleMilliseconds / (double)ShimmerCycleMilliseconds;
        var band = Math.Max(S(48), tab.Width / 2);
        var left =
            tab.Left
            - band
            + (int)Math.Round((tab.Width + band) * CubicBezier(phase, 0.4, 0, 0.6, 1));
        var clear = Color.FromArgb(0, palette.Shimmer);
        var peak = Color.FromArgb((int)Math.Round(255 * intensity), palette.Shimmer);
        canvas.FillGradient(
            inner,
            S(5),
            left,
            left + band,
            [new GradientStop(0f, clear), new GradientStop(0.5f, peak), new GradientStop(1f, clear)]
        );
    }

    static double CubicBezier(double x, double x1, double y1, double x2, double y2)
    {
        double low = 0,
            high = 1;
        for (var i = 0; i < 20; i++)
        {
            var t = (low + high) / 2;
            if (Bezier(t, x1, x2) < x)
                low = t;
            else
                high = t;
        }
        return Bezier((low + high) / 2, y1, y2);
    }

    static double Bezier(double t, double first, double second) =>
        3 * (1 - t) * (1 - t) * t * first + 3 * (1 - t) * t * t * second + t * t * t;

    static Color Blend(Color color, Color toward, double amount) =>
        Color.FromArgb(
            (int)Math.Round(toward.R + (color.R - toward.R) * amount),
            (int)Math.Round(toward.G + (color.G - toward.G) * amount),
            (int)Math.Round(toward.B + (color.B - toward.B) * amount)
        );

    void DrawGlyph(Rectangle bounds, Color color, bool cross)
    {
        var width = Math.Max(1f, scale);
        var inset = bounds.Width * (cross ? 0.26f : 0.2f);
        var left = bounds.Left + inset;
        var top = bounds.Top + inset;
        var right = bounds.Right - inset;
        var bottom = bounds.Bottom - inset;
        if (cross)
        {
            canvas.DrawLine(new PointF(left, top), new PointF(right, bottom), color, width);
            canvas.DrawLine(new PointF(left, bottom), new PointF(right, top), color, width);
        }
        else
        {
            var centerX = (left + right) / 2;
            var centerY = (top + bottom) / 2;
            canvas.DrawLine(new PointF(left, centerY), new PointF(right, centerY), color, width);
            canvas.DrawLine(new PointF(centerX, top), new PointF(centerX, bottom), color, width);
        }
    }

    int S(int value) => (int)Math.Round(value * scale);
}
