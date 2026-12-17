using System.Drawing.Imaging;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// The pop-up that says the game is newer than the mod (<see cref="Core.Overlay.AdviceText.GameUpdatedText"/>),
/// put up by <see cref="OverlayForm"/> when the advisor sends {"type":"gameUpdated"} (the bridge found
/// game scripts or fields missing: Core.Bridge.CompatMessage). It sits in the middle of the screen,
/// over the game and the overlay, in the overlay's look (<see cref="OverlayPainter.PaintGameUpdated"/>),
/// and stays until the player clicks Acknowledge. Like the overlay it is a layered, topmost window
/// that never takes the focus from the game, and it hides and shows with the overlay
/// (OverlayForm.ApplyVisibility). It is drawn once per change: no animation.
/// </summary>
internal sealed class GameUpdatedWindow : Form
{
    private RectangleF _button; // the Acknowledge button on the window, from the last paint
    private bool _hover;

    /// <summary>The player clicked Acknowledge; the window closes right after.</summary>
    public event Action? Acknowledged;

    public GameUpdatedWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; // drawn at DeviceDpi by hand, like the overlay
        Text = "Buckshot Advisor: game updated";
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
        using var content = OverlayPainter.PaintGameUpdated(DpiScale, _hover, out _button);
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

    /// <summary>The button, with a little slack around it like the overlay's buttons.</summary>
    private bool OverButton(Point p)
    {
        var r = _button;
        r.Inflate(3 * DpiScale, 3 * DpiScale);
        return r.Contains(p);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool hover = OverButton(e.Location);
        Cursor = hover ? Cursors.Hand : Cursors.Default;
        if (hover == _hover) return;
        _hover = hover;
        Repaint();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_hover) return;
        _hover = false;
        Repaint();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !OverButton(e.Location)) return;
        Acknowledged?.Invoke();
        Close();
    }
}
