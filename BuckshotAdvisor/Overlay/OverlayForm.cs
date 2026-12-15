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
/// or while there is no game window yet. It is a layered window whose pixels come from <see cref="OverlayPainter"/> through
/// UpdateLayeredWindow. It redraws when new content arrives, plus a short animation after each
/// change (the box glides to its new size, the text prints in, the charges flare on expand). The
/// only steady animation is the hopping dots of a "Waiting..." message, at a low frame rate.
/// Otherwise no timer runs, so it costs nothing while idle.
/// Its buttons (info, expand, minimize to a small tab) can be clicked without taking focus from the game; everything
/// else is on global hotkeys. <see cref="ShowAdvice"/>,
/// <see cref="ShowStatus"/> and <see cref="Post"/> may be called from any thread.
/// </summary>
internal sealed class OverlayForm : Form, IAdviceSink
{
    private const int HotkeyToggle = 1, HotkeyCorner = 2, HotkeyQuit = 3;
    private const float Margin96 = 16;

    private Advice? _advice;
    private string _status = "Waiting for the game to start...";
    private Corner _corner = Corner.TopRight;
    private PanelView _view;
    private IReadOnlyList<MoveExplanation> _explanations = [];
    private PanelImage? _panel;

    // ---- animation state ----
    private const int GlideMs = 170, RevealMs = 260, BloomStartMs = 120, BloomMs = 650;
    private const int FastFrameMs = 15, DotsFrameMs = 90;
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private long _animStart = -1_000_000;
    private SizeF _fromSize, _shownSize;
    private bool _bloom;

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
        _advice = advice;
        _explanations = [];
        Render(Animate.Change);
    });

    private string? _shownKey;

    /// <summary>Keeps the explanations if they are for the advice on screen (they arrive a moment later).</summary>
    public void ShowExplanations(IReadOnlyList<MoveExplanation> explanations) => OnUi(() =>
    {
        if (_advice?.Best is not { } best || explanations.Count == 0 || explanations[0].Move != best.Move) return;
        _explanations = explanations;
        if (_view.Info) Render(Animate.Change);
    });

    public void ShowStatus(string message) => OnUi(() =>
    {
        if (_advice == null && message == _status && _panel != null) return; // already showing it
        _shownKey = null;
        _advice = null;
        _explanations = [];
        _status = message;
        Render(Animate.Change);
    });

    /// <summary>Acts on one message from the advisor.</summary>
    public void Post(OverlayMessage m)
    {
        switch (m.Type)
        {
            case OverlayMessage.AdviceType when m.Advice != null: ShowAdvice(m.Advice); break;
            case OverlayMessage.StatusType: ShowStatus(m.Status ?? ""); break;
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
            _shownSize = _panel!.Size;
        }
        else
        {
            _fromSize = _shownSize;
            _animStart = _clock.ElapsedMilliseconds;
            _bloom = animate == Animate.Expand;
        }
        Tick();
    }

    private void Repaint(float bloom = 0)
    {
        _panel?.Dispose();
        _panel = OverlayPainter.Paint(_advice, _status, _explanations, _view, DpiScale, new Effects(bloom, _clock.Elapsed.TotalSeconds));
    }

    /// <summary>One animation frame; also schedules the next one, or stops the timer when nothing moves.</summary>
    private void Tick()
    {
        if (_panel == null || !Visible) { _timer.Stop(); return; }
        long t = _clock.ElapsedMilliseconds - _animStart;

        bool blooming = _bloom && t < BloomStartMs + BloomMs;
        bool dots = _advice == null && !_view.Minimized && !_view.Info && OverlayPainter.HasWaitingDots(_status);
        if (blooming && t >= BloomStartMs)
            Repaint((float)Math.Sin(Math.PI * (t - BloomStartMs) / BloomMs));
        else if (_bloom && !blooming) { _bloom = false; Repaint(); }
        else if (dots && t > RevealMs) Repaint();

        float glide = EaseOut(t / (float)GlideMs);
        _shownSize = new SizeF(Lerp(_fromSize.Width, _panel.Size.Width, glide), Lerp(_fromSize.Height, _panel.Size.Height, glide));
        float reveal = EaseOut(t / (float)RevealMs);

        using (var frame = ComposeFrame(Size.Round(_shownSize), reveal))
            Present(frame, CornerPosition(frame.Size));

        bool moving = t < Math.Max(GlideMs, RevealMs) || blooming;
        if (moving || dots)
        {
            _timer.Interval = moving ? FastFrameMs : DotsFrameMs;
            _timer.Start();
        }
        else _timer.Stop();
    }

    /// <summary>The frame and screen at <paramref name="size"/>, with the content printed in up to <paramref name="reveal"/>.</summary>
    private Bitmap ComposeFrame(Size size, float reveal)
    {
        var frame = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(frame);
        g.Clear(Color.Transparent);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        OverlayPainter.DrawChrome(g, frame.Size, _panel!.Tab, DpiScale);

        var screen = OverlayPainter.ScreenRect(frame.Size, _panel.Tab, DpiScale);
        if (reveal < 1) screen.Height = Math.Clamp(_panel.Size.Height * reveal - screen.Y, 0, screen.Height); // prints in, top to bottom
        g.SetClip(screen);
        if (reveal >= 1)
        {
            g.DrawImageUnscaled(_panel.Content, 0, 0);
        }
        else
        {
            using var fade = new ImageAttributes();
            fade.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Clamp(reveal * 1.5f, 0, 1) });
            var all = new Rectangle(Point.Empty, _panel.Size);
            g.DrawImage(_panel.Content, all, 0, 0, all.Width, all.Height, GraphicsUnit.Pixel, fade);
        }
        return frame;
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
        Render();
    }

    // ---- buttons ----

    private PanelButton? ButtonAt(Point p)
    {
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
        switch (ButtonAt(e.Location))
        {
            case PanelButton.Info: _view = _view with { Info = !_view.Info }; Render(Animate.Change); break;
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
                    case HotkeyToggle: _userHidden = !_userHidden; ApplyVisibility(); break;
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
