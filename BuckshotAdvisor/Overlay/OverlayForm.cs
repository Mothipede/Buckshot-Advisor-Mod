using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using BuckshotAdvisor.Core.Overlay;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>Screen corners in the order Ctrl+Alt+P cycles through them.</summary>
internal enum Corner { TopRight, BottomRight, BottomLeft, TopLeft }

/// <summary>
/// The overlay window: borderless, topmost, never focused, not in the taskbar or
/// Alt+Tab. It is a layered window whose pixels come from <see cref="OverlayPainter"/> through
/// UpdateLayeredWindow, so it only redraws when new content arrives and costs nothing when idle.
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
    private int _paintedWidth;

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // we scale by hand from DeviceDpi
        Text = "Buckshot Advisor";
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

    public void ShowAdvice(Advice advice) => OnUi(() => { _advice = advice; _explanations = []; Render(); });

    /// <summary>Keeps the explanations if they are for the advice on screen (they arrive a moment later).</summary>
    public void ShowExplanations(IReadOnlyList<MoveExplanation> explanations) => OnUi(() =>
    {
        if (_advice?.Best is not { } best || explanations.Count == 0 || explanations[0].Move != best.Move) return;
        _explanations = explanations;
        if (_view.Info) Render();
    });

    public void ShowStatus(string message) => OnUi(() => { _advice = null; _explanations = []; _status = message; Render(); });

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

    /// <summary>Paints the current content and puts it on screen in the chosen corner.</summary>
    private void Render()
    {
        if (!IsHandleCreated || !Visible) return; // redrawn when shown again
        using var bmp = _advice != null ? OverlayPainter.PaintAdvice(_advice, _explanations, _view, DpiScale) : OverlayPainter.PaintStatus(_status, _view, DpiScale);
        _paintedWidth = bmp.Width;
        Present(bmp, CornerPosition(bmp.Size));
    }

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
            var r = OverlayPainter.ButtonRect(b, _paintedWidth, OverlayPainter.Theme, DpiScale);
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
            case PanelButton.Info: _view = _view with { Info = !_view.Info }; Render(); break;
            case PanelButton.Expand: _view = new PanelView(Expanded: !_view.Expanded); Render(); break;
            case PanelButton.Minimize: _view = _view with { Minimized = !_view.Minimized }; Render(); break;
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
                    case HotkeyToggle: Visible = !Visible; break;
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
