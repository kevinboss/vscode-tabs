using System.Drawing.Drawing2D;

namespace VsCodeTabs;

internal sealed class TabStrip : Form, IAnimated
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
    readonly System.Windows.Forms.Timer cardTimer = new();
    readonly List<(IntPtr Hwnd, Rectangle Tab, Rectangle Close, TabLabel Label)> layout = [];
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
    IntPtr cardTab;
    IntPtr cardBlocked;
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
    readonly System.Windows.Forms.Timer pollTimer = new() { Interval = 30 };
    bool passThrough;
    IntPtr owner;
    Rectangle placed;
    int iconArea;
    int topInset;
    Icon? appIcon;
    (string Path, int Size) appIconKey;
    bool motion = true;
    readonly Dictionary<IntPtr, long> loadingSeen = [];
    readonly Dictionary<IntPtr, (long Start, long FadeSince)> fades = [];

    public TabStrip(TabGroup group)
    {
        this.group = group;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = palette.Background;
        Text = "Window Tabs";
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
    }

    void UpdateAnimation()
    {
        var now = Environment.TickCount64;
        motion =
            !Native.SystemParametersInfo(Native.SPI_GETCLIENTAREAANIMATION, 0, out var enabled, 0)
            || enabled;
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
        if (animating && motion && IsHandleCreated && Native.IsWindowVisible(Handle))
            FrameClock.Subscribe(this);
        else
            FrameClock.Unsubscribe(this);
    }

    double InsertProgress(IntPtr hwnd)
    {
        if (!motion || !group.IsLoading(hwnd))
            return 1;
        var elapsed = Math.Clamp(
            (Environment.TickCount64 - group.LoadingSince(hwnd)) / (double)InsertMilliseconds,
            0,
            1
        );
        return CubicBezier(elapsed, 0, 0, 0, 1);
    }

    double ShimmerIntensity(IntPtr hwnd, long now)
    {
        if (!motion)
            return 0;
        if (group.IsLoading(hwnd))
            return 1;
        if (fades.TryGetValue(hwnd, out var fade))
            return 1 - Math.Clamp((now - fade.FadeSince) / (double)FadeOutMilliseconds, 0, 1);
        return 0;
    }

    long ShimmerStart(IntPtr hwnd) =>
        group.IsLoading(hwnd) ? group.LoadingSince(hwnd)
        : fades.TryGetValue(hwnd, out var fade) ? fade.Start
        : 0;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |=
                Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED;
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        passThrough = false;
        ResetLayering();
    }

    protected override bool ShowWithoutActivation => true;

    public Palette Colors => palette;

    public float DpiScale => scale;

    public Rectangle ScreenBounds
    {
        get
        {
            if (!Native.IsWindowVisible(Handle))
                return Rectangle.Empty;
            Native.GetWindowRect(Handle, out var rect);
            return rect.ToRectangle();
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

    public void Attach(IntPtr parent)
    {
        var handle = Handle;
        if (parent == owner && Native.GetParent(handle) == parent)
            return;
        owner = parent;
        var current = Native.GetParent(handle);
        var wasTopLevel = current == IntPtr.Zero || current == Native.GetDesktopWindow();
        var style = Native.GetWindowLongPtr(handle, Native.GWL_STYLE).ToInt64();
        style = (style & ~Native.WS_POPUP) | Native.WS_CHILD | Native.WS_CLIPSIBLINGS;
        Native.SetWindowLongPtr(handle, Native.GWL_STYLE, new IntPtr(style));
        Native.SetParent(handle, parent);
        if (wasTopLevel)
            ResetLayering();
    }

    void ResetLayering()
    {
        var exStyle = Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64();
        Native.SetWindowLongPtr(
            Handle,
            Native.GWL_EXSTYLE,
            new IntPtr(exStyle & ~(long)Native.WS_EX_LAYERED)
        );
        Native.SetWindowLongPtr(
            Handle,
            Native.GWL_EXSTYLE,
            new IntPtr(exStyle | Native.WS_EX_LAYERED)
        );
        Native.SetLayeredWindowAttributes(Handle, 0, 255, Native.LWA_ALPHA);
    }

    public IntPtr AttachedTo => owner;

    public void Mirror(TabStrip source, IntPtr parent, TitleBar from, TitleBar to, float newScale)
    {
        SetScale(newScale);
        iconArea = source.iconArea + to.LeftInset - from.LeftInset;
        topInset = source.topInset;
        placed = source.placed;
        hoverDelay = source.hoverDelay;
        tabGap = source.tabGap;
        if (palette != source.palette)
        {
            palette = source.palette;
            BackColor = palette.Background;
        }
        Attach(parent);
        Native.GetWindowRect(source.Handle, out var rect);
        var bounds = rect.ToRectangle();
        var origin = bounds.Location;
        Native.ScreenToClient(source.owner, ref origin);
        var width = Math.Max(0, bounds.Width - to.RightInset + from.RightInset);
        var height = Math.Max(0, bounds.Height + to.Height - from.Height);
        Native.SetWindowPos(
            Handle,
            Native.HWND_TOP,
            origin.X,
            origin.Y + to.Top - from.Top,
            width,
            height,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW
        );
        Invalidate();
        Update();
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
        if (owner != IntPtr.Zero)
            Attach(owner);
        var origin = bounds.Location;
        Native.ScreenToClient(owner, ref origin);
        Native.SetWindowPos(
            Handle,
            Native.HWND_TOP,
            origin.X,
            origin.Y,
            bounds.Width,
            bounds.Height,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW
        );
        Invalidate();
        Update();
    }

    void Recover()
    {
        if (owner == IntPtr.Zero)
            return;
        if (!Native.IsWindow(owner))
        {
            if (IsHandleCreated)
                HideStrip();
            return;
        }
        if (IsHandleCreated && Native.GetParent(Handle) == owner)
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
        if (Native.IsWindowVisible(Handle))
            Native.ShowWindow(Handle, Native.SW_HIDE);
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
        BackColor = colors.Background;
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE)
        {
            m.Result = Native.MA_NOACTIVATE;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        UpdateAnimation();
        Arrange();
        var now = Environment.TickCount64;
        var graphics = e.Graphics;
        graphics.Clear(palette.Background);
        DrawAppIcon(graphics);

        bool IsActive(int index) =>
            group.PendingCount > 0
                ? layout[index].Hwnd == TabGroup.Placeholder(group.PendingCount - 1)
                : layout[index].Hwnd == group.Active;
        bool IsHovered(int index) =>
            index == hoverIndex && !TabGroup.IsPlaceholder(layout[index].Hwnd);
        bool IsHighlighted(int index) => IsActive(index) || IsHovered(index);

        using (var separator = new SolidBrush(palette.Separator))
        {
            for (var i = 0; i + 1 < layout.Count; i++)
            {
                if (IsHighlighted(i) || IsHighlighted(i + 1))
                    continue;
                var x = (layout[i].Tab.Right + layout[i + 1].Tab.Left) / 2;
                var height = S(16);
                var tab = layout[i].Tab;
                graphics.FillRectangle(
                    separator,
                    x,
                    tab.Top + (tab.Height - height) / 2,
                    Math.Max(1, S(1)),
                    height
                );
            }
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
                    graphics,
                    Fade(palette.ActiveBackground),
                    tab,
                    palette.ActiveOutline.IsEmpty ? default : Fade(palette.ActiveOutline)
                );
            else if (isHovered)
                FillRounded(graphics, Fade(palette.HoverBackground), tab);
            DrawShimmer(
                graphics,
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
                    FillRounded(
                        graphics,
                        isActive ? palette.ButtonHover : palette.HoverButton,
                        close
                    );
                DrawGlyph(graphics, close, Fade(nameColor), cross: true);
            }
        }

        if (hoverPlus)
            FillRounded(graphics, palette.IconHover, plus);
        DrawGlyph(graphics, plus, palette.Icon, cross: false);
        LabelText.Draw(graphics, ClientSize, runs);

        if (dropIndex >= 0 && layout.Count > 0)
        {
            var edge =
                dropIndex < layout.Count
                    ? layout[dropIndex].Tab.Left - S(1)
                    : layout[^1].Tab.Right + S(1);
            var tab = layout[0].Tab;
            using var marker = new SolidBrush(palette.ActiveText);
            graphics.FillRectangle(marker, edge - S(1), tab.Top, Math.Max(2, S(2)), tab.Height);
        }
    }

    public void SetDropIndex(int index)
    {
        if (index == dropIndex)
            return;
        dropIndex = index;
        Invalidate();
    }

    public Rectangle TabScreenBounds(IntPtr hwnd)
    {
        Arrange();
        var index = layout.FindIndex(entry => entry.Hwnd == hwnd);
        if (index < 0)
            return Rectangle.Empty;
        var tab = layout[index].Tab;
        var origin = ScreenBounds.Location;
        return new Rectangle(origin.X + tab.X, origin.Y + tab.Y, tab.Width, tab.Height);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        HideCard();
        Arrange();
        var pressed = IndexAt(e.Location);
        cardBlocked = pressed >= 0 ? layout[pressed].Hwnd : IntPtr.Zero;
        if (e.Button != MouseButtons.Left)
            return;
        var index = IndexAt(e.Location);
        if (
            index < 0
            || TabGroup.IsPlaceholder(layout[index].Hwnd)
            || layout[index].Close.Contains(e.Location)
        )
            return;

        dragIndex = index;
        dragOrigin = e.Location;
        dragging = false;
        group.Switch(layout[index].Hwnd);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Arrange();
        if (dragIndex >= 0 && e.Button == MouseButtons.Left)
        {
            if (
                !dragging
                && dragIndex < layout.Count
                && (Math.Abs(e.X - dragOrigin.X) > S(4) || Math.Abs(e.Y - dragOrigin.Y) > S(4))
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

        var hovered = IndexAt(e.Location);
        var overClose = hovered >= 0 && layout[hovered].Close.Contains(e.Location);
        var overPlus = plus.Contains(e.Location);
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
                : IntPtr.Zero
        );
    }

    void UpdateCard(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && hwnd == cardBlocked)
            return;
        cardBlocked = IntPtr.Zero;
        if (hwnd == cardTab)
            return;
        var recent = card.Showing || Environment.TickCount64 - cardHiddenAt < CardGraceMilliseconds;
        HideCard();
        cardTab = hwnd;
        if (hwnd == IntPtr.Zero)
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
        cardTab = IntPtr.Zero;
        if (!card.Showing)
            return;
        card.HideCard();
        cardHiddenAt = Environment.TickCount64;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        Arrange();
        var index = IndexAt(e.Location);
        if (index >= 0 && TabGroup.IsPlaceholder(layout[index].Hwnd))
            index = -1;
        if (e.Button == MouseButtons.Left && !dragging)
        {
            if (index >= 0 && layout[index].Close.Contains(e.Location))
                group.Close(layout[index].Hwnd);
            else if (plus.Contains(e.Location))
                group.NewTab();
        }
        else if (e.Button == MouseButtons.Middle && index >= 0)
        {
            group.Close(layout[index].Hwnd);
        }
        dragIndex = -1;
        dragging = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hoverIndex = -1;
        hoverClose = false;
        hoverPlus = false;
        HideCard();
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            FrameClock.Unsubscribe(this);
            cardTimer.Dispose();
            card.Dispose();
            pollTimer.Dispose();
            appIcon?.Dispose();
        }
        base.Dispose(disposing);
    }

    void StayOnTop()
    {
        if (owner == IntPtr.Zero || !Native.IsWindowVisible(Handle))
            return;
        var above = Native.GetWindow(Handle, Native.GW_HWNDPREV);
        while (above != IntPtr.Zero && !Native.IsWindowVisible(above))
            above = Native.GetWindow(above, Native.GW_HWNDPREV);
        if (above != IntPtr.Zero)
            Native.SetWindowPos(
                Handle,
                Native.HWND_TOP,
                0,
                0,
                0,
                0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE
            );
    }

    void UpdatePassThrough()
    {
        if (!Native.IsWindowVisible(Handle) || MouseButtons != MouseButtons.None)
            return;
        Native.GetCursorPos(out var cursor);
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
        var style = Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64();
        style = value ? style | Native.WS_EX_TRANSPARENT : style & ~(long)Native.WS_EX_TRANSPARENT;
        Native.SetWindowLongPtr(Handle, Native.GWL_EXSTYLE, new IntPtr(style));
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

    void DrawAppIcon(Graphics graphics)
    {
        var size = S(AppIconDip);
        if (iconArea < size || owner == IntPtr.Zero || Win.ProcessPath(owner) is not { } path)
            return;
        if (appIconKey != (path, size))
        {
            appIcon?.Dispose();
            appIcon = Icon.ExtractIcon(path, 0, size);
            appIconKey = (path, size);
        }
        if (appIcon is not null)
            graphics.DrawIcon(
                appIcon,
                new Rectangle(
                    (S(AppIconSlotDip) - size) / 2,
                    (ClientSize.Height - size) / 2,
                    size,
                    size
                )
            );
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

    GraphicsPath RoundedPath(Rectangle bounds)
    {
        var diameter = Math.Min(S(5) * 2, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        if (diameter <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    void FillRounded(Graphics graphics, Color color, Rectangle bounds, Color border = default)
    {
        if (bounds.Width <= 1 || bounds.Height <= 1)
            return;
        var outline = border.IsEmpty
            ? bounds
            : new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        using var path = RoundedPath(outline);
        using var brush = new SolidBrush(color);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.FillPath(brush, path);
        if (!border.IsEmpty)
        {
            using var pen = new Pen(border, Math.Max(1f, (float)Math.Floor(scale)));
            graphics.DrawPath(pen, path);
        }
        graphics.SmoothingMode = SmoothingMode.Default;
    }

    void DrawShimmer(Graphics graphics, Rectangle tab, double intensity, long elapsed)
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
        var bandBounds = new Rectangle(left, tab.Top, band, tab.Height);
        var clear = Color.FromArgb(0, palette.Shimmer);
        var peak = Color.FromArgb((int)Math.Round(255 * intensity), palette.Shimmer);
        using var brush = new LinearGradientBrush(
            bandBounds,
            clear,
            clear,
            LinearGradientMode.Horizontal
        )
        {
            InterpolationColors = new ColorBlend
            {
                Colors = [clear, peak, clear],
                Positions = [0f, 0.5f, 1f],
            },
        };
        using var clip = RoundedPath(inner);
        var state = graphics.Save();
        graphics.SetClip(clip);
        graphics.FillRectangle(brush, bandBounds);
        graphics.Restore(state);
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

    void DrawGlyph(Graphics graphics, Rectangle bounds, Color color, bool cross)
    {
        using var pen = new Pen(color, Math.Max(1f, scale));
        var inset = bounds.Width * (cross ? 0.26f : 0.2f);
        var left = bounds.Left + inset;
        var top = bounds.Top + inset;
        var right = bounds.Right - inset;
        var bottom = bounds.Bottom - inset;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (cross)
        {
            graphics.DrawLine(pen, left, top, right, bottom);
            graphics.DrawLine(pen, left, bottom, right, top);
        }
        else
        {
            var centerX = (left + right) / 2;
            var centerY = (top + bottom) / 2;
            graphics.DrawLine(pen, left, centerY, right, centerY);
            graphics.DrawLine(pen, centerX, top, centerX, bottom);
        }
        graphics.SmoothingMode = SmoothingMode.Default;
    }

    int S(int value) => (int)Math.Round(value * scale);
}
