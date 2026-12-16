using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using BuckshotAdvisor.Core.Overlay;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>Screen corners in the order Ctrl+Alt+P cycles through them.</summary>
internal enum Corner { TopRight, BottomRight, BottomLeft, TopLeft }

/// <summary>
/// The overlay window: borderless, topmost, never focused, not in the taskbar or
/// Alt+Tab. It is only on screen while the game is in front (see <see cref="GameWindowTracker"/>),
/// or while there is no game window yet.
/// It is a layered window whose pixels come from <see cref="OverlayPainter"/> through
/// UpdateLayeredWindow. After each change the box glides to its new size and the text prints in.
/// While the panel is up, a ~14 fps timer keeps the charges breathing (the last one flickers), the
/// text wavering slightly and a faint scan bar rolling, like an old screen. Only the frame is
/// recomposed for that: the text is painted once per change and the frame/screen once per size.
/// Minimized to its tab or hidden, the timer stops.
/// A panel taller than the screen's working area (the info view, on a small or zoomed screen) is
/// cut to fit and scrolls with the mouse wheel under a fixed title bar; the text is never shrunk.
/// Its buttons (info, expand, minimize to a small tab) can be clicked without taking focus from the game; everything
/// else is on global hotkeys. <see cref="ShowAdvice"/>,
/// <see cref="ShowStatus(string)"/> and <see cref="Post"/> may be called from any thread.
/// </summary>
internal sealed class OverlayForm : Form, IAdviceSink
{
    private const int HotkeyToggle = 1, HotkeyCorner = 2, HotkeyQuit = 3;
    private const float Margin96 = 16;

    private Advice? _advice;
    private string? _shownKey; // the advice on screen, as sent: the same again isn't replayed
    private string _status = "Waiting for the game to start...";
    private string? _waiverName; // with the status: the name typed on the waiver, drawn in its slots
    private Corner _corner = Corner.TopRight;
    private PanelView _view;
    private readonly PanelViewLock _viewLock = new(); // GOD: plain compact panel, no buttons
    private IReadOnlyList<MoveExplanation> _explanations = [];
    private PanelImage? _panel;

    // ---- animation state ----
    private const int GlideMs = 170, RevealMs = 260, BloomStartMs = 120, BloomMs = 650;
    /// <summary>Frame times: smooth during a transition, slow for the steady glow and flicker.</summary>
    private const int FastFrameMs = 15, IdleFrameMs = 70;
    private const double PulseSeconds = 2.6, ScanBarSeconds = 7;
    private Bitmap? _chrome; // frame and screen for the current size, drawn once per size
    private (Size Size, bool Tab) _chromeKey;
    private bool _lastChargeOn = true;
    private float _flicker = 1f;
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private long _animStart = -1_000_000;
    private SizeF _fromSize, _shownSize;
    private bool _bloom;
    private readonly InfoBloom _infoBloom = new(); // the i button, when the best move changes

    // ---- scrolling a panel taller than the screen (the info view) ----
    private const float WheelStep96 = 48;
    private int _scroll; // pixels of content scrolled up under the title bar

    // ---- following the game window ----
    private GameWindowTracker? _tracker;
    private bool _followShow = true; // what the tracker wants: shown unless the game is minimized or not in front
    private bool _userHidden;        // Ctrl+Alt+O

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // we scale by hand from DeviceDpi
        Text = "Buckshot Advisor";
        _timer.Tick += (_, _) => Tick();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    // ---- content, callable from any thread ----

    public void ShowAdvice(Advice advice) => OnUi(() =>
    {
        // The same advice again (e.g. resent after a reconnect) shouldn't replay the animation.
        string key = OverlayMessage.ForAdvice(advice).ToLine();
        if (key == _shownKey) return;
        _shownKey = key;
        _view = _viewLock.OnMessage(_view, null);
        _infoBloom.OnAdvice(AdviceText.Headline(advice), _clock.ElapsedMilliseconds, quiet: _view.Info);
        _advice = advice;
        _explanations = [];
        Render(Animate.Change);
    });

    /// <summary>Keeps the explanations if they are for the advice on screen (they arrive a moment later).</summary>
    public void ShowExplanations(IReadOnlyList<MoveExplanation> explanations) => OnUi(() =>
    {
        if (_advice?.Best is not { } best || explanations.Count == 0 || explanations[0].Move != best.Move) return;
        _explanations = explanations;
        if (_view.Info) Render(Animate.Change);
    });

    public void ShowStatus(string message) => ShowStatus(message, null);

    /// <summary>The waiver's status with the name typed so far in its slots.</summary>
    public void ShowWaiver(string status, string name) => ShowStatus(status, name);

    private void ShowStatus(string message, string? waiverName) => OnUi(() =>
    {
        bool sameStatus = _advice == null && message == _status && _panel != null;
        if (sameStatus && waiverName == _waiverName) return; // already showing it
        // A letter typed on the waiver lands in its slot at once, like a key strike: no print-in.
        bool typing = sameStatus && waiverName != null && _waiverName != null;
        _view = _viewLock.OnMessage(_view, message);
        _shownKey = null;
        _advice = null;
        _explanations = [];
        _status = message;
        _waiverName = waiverName;
        Render(typing ? Animate.None : Animate.Change);
    });

    /// <summary>Acts on one message from the advisor.</summary>
    public void Post(OverlayMessage m)
    {
        switch (m.Type)
        {
            case OverlayMessage.AdviceType when m.Advice != null: ShowAdvice(m.Advice); break;
            case OverlayMessage.StatusType: ShowStatus(m.Status ?? "", m.Name); break;
            case OverlayMessage.ExplainType when m.Explanations != null: ShowExplanations(m.Explanations); break;
            case OverlayMessage.QuitType: CloseSoon(); break;
        }
    }

    /// <summary>Closes the overlay from any thread.</summary>
    public void CloseSoon() => OnUi(Close);

    /// <summary>True when the player closed it with Ctrl+Alt+Q, which quits the whole advisor.</summary>
    public bool QuitByUser { get; private set; }

    private void OnUi(Action action)
    {
        if (!InvokeRequired) { action(); return; }
        try { BeginInvoke(action); }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { /* closing */ }
    }

    // ---- drawing ----

    private float DpiScale => Math.Max(1f, DeviceDpi / 96f);

    private enum Animate { None, Change, Expand }

    /// <summary>
    /// Repaints the content for the current state. With <paramref name="animate"/>, the box glides
    /// from its old size and the text prints in top to bottom (and on expand, the charges flare);
    /// without, the new picture just appears (first show, corner or DPI change).
    /// </summary>
    private void Render(Animate animate = Animate.None)
    {
        if (!IsHandleCreated || !Visible) return; // redrawn when shown again
        bool wasShown = _panel != null;
        Repaint();
        if (animate == Animate.None || !wasShown)
        {
            _animStart = -1_000_000;
            _shownSize = WindowSize();
        }
        else
        {
            _fromSize = _shownSize;
            _animStart = _clock.ElapsedMilliseconds;
            _bloom = animate == Animate.Expand;
        }
        Tick();
    }

    private void Repaint()
    {
        _panel?.Dispose();
        if (!_view.Info) _scroll = 0; // only the info view keeps its place while it updates
        _panel = OverlayPainter.Paint(_advice, _status, _explanations, _view, DpiScale, new Effects(_clock.Elapsed.TotalSeconds), _waiverName);
    }

    /// <summary>
    /// One animation frame; also schedules the next one. While the panel is shown (not minimized
    /// or hidden) it keeps running at a low frame rate for the glow and flicker; only the frame is
    /// recomposed then, the text is not repainted. Minimized or hidden, the timer stops.
    /// </summary>
    private void Tick()
    {
        if (_panel == null || !Visible) { _timer.Stop(); return; }
        long t = _clock.ElapsedMilliseconds - _animStart;
        double seconds = _clock.Elapsed.TotalSeconds;

        bool dots = _advice == null && !_view.Minimized && !_view.Info && OverlayPainter.HasWaitingDots(_status);
        if (dots && t > RevealMs) Repaint();

        // Charges: a slow breathe all the time, plus a flare right after expanding.
        float breathe = 0.35f * (float)(0.5 + 0.5 * Math.Sin(2 * Math.PI * seconds / PulseSeconds));
        float flare = _bloom && t >= BloomStartMs && t < BloomStartMs + BloomMs ? (float)Math.Sin(Math.PI * (t - BloomStartMs) / BloomMs) : 0;
        if (_bloom && t >= BloomStartMs + BloomMs) _bloom = false;
        float bloom = Math.Max(breathe, flare);

        // A last charge stutters like a failing bulb: mostly on, dropping out now and then.
        _lastChargeOn = Random.Shared.NextDouble() > (_lastChargeOn ? 0.18 : 0.55);
        // Old-screen flicker: the text brightness wavers a little, with the odd dip.
        _flicker = OverlayPainter.Theme.ScanlineAlpha <= 0 ? 1f // the plain theme stays steady
            : Random.Shared.NextDouble() < 0.03 ? 0.78f : 0.94f + 0.06f * Random.Shared.NextSingle();

        float glide = EaseOut(t / (float)GlideMs);
        var target = WindowSize();
        _shownSize = new SizeF(Lerp(_fromSize.Width, target.Width, glide), Lerp(_fromSize.Height, target.Height, glide));
        float reveal = EaseOut(t / (float)RevealMs);
        float scanBar = (float)(seconds / ScanBarSeconds % 1.0);

        long now = _clock.ElapsedMilliseconds;
        bool infoBloom = _infoBloom.Active && !_view.Info && !_view.Locked && !_view.Minimized;
        using (var frame = ComposeFrame(Size.Round(_shownSize), reveal, bloom, scanBar, infoBloom ? _infoBloom.Amount(now) : 0))
            Present(frame, CornerPosition(frame.Size));

        bool moving = t < Math.Max(GlideMs, RevealMs) || _bloom || infoBloom;
        bool alive = !_panel.Tab;
        if (moving || alive || dots)
        {
            _timer.Interval = moving ? FastFrameMs : IdleFrameMs;
            _timer.Start();
        }
        else _timer.Stop();
    }

    /// <summary>
    /// The frame and screen at <paramref name="size"/>, the content printed in up to
    /// <paramref name="reveal"/> and flickering slightly, then the glowing charges and the scan bar.
    /// </summary>
    private Bitmap ComposeFrame(Size size, float reveal, float bloom, float scanBar, float infoBloom = 0)
    {
        size = new Size(Math.Max(1, size.Width), Math.Max(1, size.Height));
        var frame = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(frame);
        g.Clear(Color.Transparent);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.DrawImageUnscaled(Chrome(size, _panel!.Tab), 0, 0);
        if (_panel.Tab) { g.DrawImageUnscaled(_panel.Content, 0, 0); return frame; }

        var screen = OverlayPainter.ScreenRect(size, false, DpiScale);
        if (reveal < 1) screen.Height = Math.Clamp(WindowSize().Height * reveal - screen.Y, 0, screen.Height); // prints in, top to bottom
        g.SetClip(screen);
        using (var fade = new ImageAttributes())
        {
            fade.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Clamp(reveal * 1.5f, 0, 1) * _flicker });
            int width = _panel.Size.Width, height = _panel.Size.Height, scroll = Math.Clamp(_scroll, 0, MaxScroll());
            if (scroll == 0)
                g.DrawImage(_panel.Content, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel, fade);
            else
            {
                // The title bar stays; the rows scroll up beneath it.
                int header = (int)Math.Ceiling(OverlayPainter.HeaderHeight(DpiScale));
                g.DrawImage(_panel.Content, new Rectangle(0, 0, width, header), 0, 0, width, header, GraphicsUnit.Pixel, fade);
                g.SetClip(RectangleF.FromLTRB(screen.Left, header, screen.Right, screen.Bottom));
                g.DrawImage(_panel.Content, new Rectangle(0, header, width, height - header - scroll), 0, header + scroll, width, height - header - scroll, GraphicsUnit.Pixel, fade);
            }
            if (MaxScroll() > 0)
                OverlayPainter.DrawScrollThumb(g, screen, OverlayPainter.HeaderHeight(DpiScale),
                    scroll / (float)height, (scroll + size.Height) / (float)height, DpiScale);
            g.SetClip(screen);
        }
        OverlayPainter.DrawButtonBloom(g, PanelButton.Info, _panel.Size.Width, infoBloom * Math.Clamp(reveal * 1.5f, 0, 1), DpiScale);
        OverlayPainter.DrawBolts(g, _panel.Bolts, bloom, _lastChargeOn, DpiScale);
        OverlayPainter.DrawScanBar(g, screen, scanBar, DpiScale);
        return frame;
    }

    /// <summary>The frame and screen for a size, kept until the size changes (only during a glide).</summary>
    private Bitmap Chrome(Size size, bool tab)
    {
        if (_chrome != null && _chromeKey == (size, tab)) return _chrome;
        _chrome?.Dispose();
        _chrome = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(_chrome))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            OverlayPainter.DrawChrome(g, size, tab, DpiScale);
        }
        _chromeKey = (size, tab);
        return _chrome;
    }

    /// <summary>
    /// The window's size for the current panel: the panel's own size, but never taller than the
    /// screen's working area (less the margins). What doesn't fit scrolls with the mouse wheel.
    /// </summary>
    private Size WindowSize()
    {
        if (_panel == null) return Size.Empty;
        if (_panel.Tab) return _panel.Size;
        var area = (Screen.PrimaryScreen ?? Screen.FromHandle(Handle)).WorkingArea;
        int room = area.Height - 2 * (int)(Margin96 * DpiScale);
        int minimum = (int)(OverlayPainter.HeaderHeight(DpiScale) * 3);
        return new Size(_panel.Size.Width, PanelScroll.VisibleHeight(_panel.Size.Height, room, minimum));
    }

    /// <summary>How far the panel on screen can scroll: 0 when it fits.</summary>
    private int MaxScroll() => _panel == null ? 0 : PanelScroll.Max(_panel.Size.Height, WindowSize().Height);

    /// <summary>
    /// The wheel scrolls a panel that doesn't fit on the screen. Windows sends it to the window
    /// under the mouse, so the overlay still never needs the focus.
    /// </summary>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int max = MaxScroll();
        if (max <= 0) return;
        int scroll = PanelScroll.Wheel(_scroll, e.Delta, WheelStep96 * DpiScale, max);
        if (scroll == _scroll) return;
        _scroll = scroll;
        Tick();
    }

    private static float EaseOut(float p) { p = Math.Clamp(p, 0, 1); return 1 - (1 - p) * (1 - p) * (1 - p); }
    private static float Lerp(float a, float b, float p) => a + (b - a) * p;

    private Point CornerPosition(Size size)
    {
        var area = (Screen.PrimaryScreen ?? Screen.FromHandle(Handle)).WorkingArea;
        int m = (int)(Margin96 * DpiScale);
        int left = area.Left + m, right = area.Right - m - size.Width;
        int top = area.Top + m, bottom = area.Bottom - m - size.Height;
        return _corner switch
        {
            Corner.TopRight => new(right, top),
            Corner.BottomRight => new(right, bottom),
            Corner.BottomLeft => new(left, bottom),
            _ => new(left, top),
        };
    }

    /// <summary>
    /// Copies the bitmap into a top-down 32bpp DIB section (premultiplied BGRA, which is what
    /// UpdateLayeredWindow wants) and hands it to the window with per-pixel alpha.
    /// </summary>
    private void Present(Bitmap bmp, Point position)
    {
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = bmp.Width,
            biHeight = -bmp.Height, // negative = top-down rows, matching GDI+
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BI_RGB,
        };
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr dib = CreateDIBSection(screenDc, ref header, DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = SelectObject(memDc, dib);
        try
        {
            // LockBits with UserInputBuffer writes the pixels straight into the DIB's memory.
            var target = new BitmapData { Width = bmp.Width, Height = bmp.Height, Stride = bmp.Width * 4, Scan0 = bits, PixelFormat = PixelFormat.Format32bppPArgb };
            var rect = new Rectangle(Point.Empty, bmp.Size);
            bmp.LockBits(rect, ImageLockMode.ReadOnly | ImageLockMode.UserInputBuffer, PixelFormat.Format32bppPArgb, target);
            bmp.UnlockBits(target);

            var dst = new POINT(position.X, position.Y);
            var size = new SIZE(bmp.Width, bmp.Height);
            var src = new POINT(0, 0);
            var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(dib);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // Covers the first show too.
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); Render(); }

    // ---- showing only with the game in front ----

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _tracker ??= new GameWindowTracker(show => { _followShow = show; ApplyVisibility(); });
        _tracker.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _tracker?.Dispose();
        _tracker = null;
        base.OnFormClosed(e);
    }

    /// <summary>On screen when the game is in front (or there is no game yet) and the player hasn't hidden it.</summary>
    private void ApplyVisibility()
    {
        bool want = _followShow && !_userHidden;
        if (Visible == want || IsDisposed) return;
        Visible = want;
        // Back above the game, in case it raised itself (e.g. going fullscreen) while we were hidden.
        if (want) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true; // don't let WinForms resize us; we repaint at the new scale instead
        base.OnDpiChanged(e);
        _chrome?.Dispose();
        _chrome = null;
        Render();
    }

    // ---- buttons ----

    private PanelButton? ButtonAt(Point p)
    {
        if (_view.Locked) return null;
        if (_view.Minimized) return PanelButton.Minimize; // the whole tab opens it again
        foreach (var b in Enum.GetValues<PanelButton>())
        {
            var r = OverlayPainter.ButtonRect(b, _panel?.Size.Width ?? 0, OverlayPainter.Theme, DpiScale);
            r.Inflate(3 * DpiScale, 3 * DpiScale); // a little slack around small targets
            if (r.Contains(p)) return b;
        }
        return null;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        var button = ButtonAt(e.Location);
        if (button != null) _scroll = 0; // a new view starts at its top
        switch (button)
        {
            case PanelButton.Info: _infoBloom.Stop(); _view = _view with { Info = !_view.Info }; Render(Animate.Change); break;
            case PanelButton.Expand:
                _view = new PanelView(Expanded: !_view.Expanded);
                Render(_view.Expanded ? Animate.Expand : Animate.Change);
                break;
            case PanelButton.Minimize: _view = _view with { Minimized = !_view.Minimized }; Render(Animate.Change); break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = ButtonAt(e.Location) != null ? Cursors.Hand : Cursors.Default;
    }

    // ---- hotkeys and window messages ----

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // If another app already owns a combination, that hotkey just doesn't work; nothing else breaks.
        const uint mods = MOD_CONTROL | MOD_ALT | MOD_NOREPEAT;
        RegisterHotKey(Handle, HotkeyToggle, mods, (uint)Keys.O);
        RegisterHotKey(Handle, HotkeyCorner, mods, (uint)Keys.P);
        RegisterHotKey(Handle, HotkeyQuit, mods, (uint)Keys.Q);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _timer.Stop();
        _chrome?.Dispose();
        _chrome = null;
        UnregisterHotKey(Handle, HotkeyToggle);
        UnregisterHotKey(Handle, HotkeyCorner);
        UnregisterHotKey(Handle, HotkeyQuit);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_HOTKEY:
                switch ((int)m.WParam)
                {
                    case HotkeyToggle: if (_followShow) { _userHidden = !_userHidden; ApplyVisibility(); } break; // nothing to toggle while the game is away
                    case HotkeyCorner: _corner = (Corner)(((int)_corner + 1) % 4); Render(); break;
                    case HotkeyQuit: QuitByUser = true; Close(); break;
                }
                return;
            case WM_MOUSEACTIVATE:
                m.Result = MA_NOACTIVATE; // belt and braces: never take focus from the game
                return;
        }
        base.WndProc(ref m);
    }
}
