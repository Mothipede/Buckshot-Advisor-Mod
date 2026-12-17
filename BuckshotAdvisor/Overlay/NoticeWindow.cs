using System.Drawing.Imaging;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// A pop-up put up by <see cref="OverlayForm"/>, one at a time: the game is newer than the mod (the
/// advisor sent {"type":"gameUpdated"}: the bridge found game scripts or fields missing, see
/// Core.Bridge.CompatMessage; <see cref="OverlayPainter.PaintGameUpdated"/>), or a newer release of
/// the mod is out (<see cref="Core.Overlay.ModUpdate"/>; <see cref="OverlayPainter.PaintModOutdated"/>).
/// The detailed stats window at the end of a match is one too, apart from the queue, with no buttons:
/// the panel's hide button closes it (<see cref="OverlayPainter.PaintMatchStats"/>). Its painter gives
/// hover zones instead (one per move on the trace and in the table): pointing at one repaints it with
/// that move's box, and clicking does nothing.
/// It sits in the middle of the screen, over the game and the overlay, in the overlay's look, and
/// stays until the player clicks one of its buttons. Like the overlay it is a layered, topmost window
/// that never takes the focus from the game, and it hides and shows with the overlay
/// (OverlayForm.FollowWithPopup). It is drawn once per change: no animation.
/// </summary>
internal sealed class NoticeWindow : Form
{
    /// <summary>Paints the pop-up at a scale with the hovered button or zone (-1: none), giving each one's place.</summary>
    public delegate PanelImage Painter(int hover, float scale, out RectangleF[] buttons);

    private readonly Painter _paint;
    private readonly bool _zones; // the painter's places are hover zones, not buttons
    private RectangleF[] _buttons = []; // the buttons on the window, from the last paint
    private int _hover = -1;

    /// <summary>The player clicked the button at this index; the window closes right after.</summary>
    public event Action<int>? Clicked;

    /// <param name="zones">True when what the painter gives are places to hover, not buttons to click.</param>
    public NoticeWindow(string title, Painter paint, bool zones = false)
    {
        _paint = paint;
        _zones = zones;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // drawn at DeviceDpi by hand, like the overlay
        Text = $"Buckshot Advisor: {title}";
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

    private float DpiScale => Math.Max(1f, DeviceDpi / 96f);

    /// <summary>Draws the pop-up (frame, screen, content) and puts it in the middle of the screen's working area.</summary>
    private void Repaint()
    {
        if (!IsHandleCreated || !Visible) return; // drawn when shown
        using var content = _paint(_hover, DpiScale, out _buttons);
        using var frame = new Bitmap(content.Size.Width, content.Size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            OverlayPainter.DrawChrome(g, frame.Size, tab: false, DpiScale, screws: false);
            g.DrawImageUnscaled(content.Content, 0, 0);
        }
        var area = (Screen.PrimaryScreen ?? Screen.FromHandle(Handle)).WorkingArea;
        var at = new Point(area.Left + (area.Width - frame.Width) / 2, area.Top + (area.Height - frame.Height) / 2);
        LayeredWindow.Present(Handle, frame, at);
    }

    /// <summary>Puts it back on top of everything, the overlay included (after the game was in front again).</summary>
    public void KeepOnTop() => SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    // Covers the first show too.
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); Repaint(); }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true; // don't let WinForms resize us; we repaint at the new scale instead
        base.OnDpiChanged(e);
        Repaint();
    }

    /// <summary>The button under <paramref name="p"/>, with a little slack around each like the overlay's buttons; -1 for none.</summary>
    private int ButtonAt(Point p)
    {
        for (int i = 0; i < _buttons.Length; i++)
        {
            var r = _buttons[i];
            if (!_zones) r.Inflate(3 * DpiScale, 3 * DpiScale); // zones touch: no slack
            if (r.Contains(p)) return i;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hover = ButtonAt(e.Location);
        Cursor = hover >= 0 && !_zones ? Cursors.Hand : Cursors.Default;
        if (hover == _hover) return;
        _hover = hover;
        Repaint();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0) return;
        _hover = -1;
        Repaint();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int at = e.Button == MouseButtons.Left && !_zones ? ButtonAt(e.Location) : -1;
        if (at < 0) return;
        Clicked?.Invoke(at);
        Close();
    }
}
