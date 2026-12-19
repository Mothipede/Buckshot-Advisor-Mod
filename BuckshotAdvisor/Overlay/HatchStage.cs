using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// A see-through window above the overlay where the cheat hatch's loose parts move: screws dropping
/// to the bottom of the screen, and the panel swinging on its last screw, then falling away.
///
/// Light on purpose. The window is only as big as the box around what is moving, sized again each
/// frame, and the timer stops once nothing moves (a panel hanging still stays drawn, at no cost).
/// Clear pixels let clicks through to the game; the panel itself catches them, and a click on the
/// screw it hangs on raises <see cref="PivotClicked"/>.
/// </summary>
internal sealed class HatchStage : Form
{
    // About 66 frames a second while something moves.
    private const int FrameMs = 15;

    // Frame timer, clock, the falling screws, and the DPI scale.
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = FrameMs };
    private readonly LayeredWindow _surface = new(); // the window's drawing buffer, kept between frames
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<FallingScrew> _screws = [];
    private readonly float _scale;
    // Clock time of the last frame.
    private long _lastTick;

    // The swinging / falling panel and its picture.
    private SwingingPlate? _plate;
    private Bitmap? _plateImage;
    private float _pivotAngle;    // the slot of the screw it hangs on, drawn on top
    private float _fade = 1;      // the panel's opacity, for the switch's fade to black

    /// <summary>The screw the panel hangs on was clicked.</summary>
    public event Action? PivotClicked;

    /// <summary>A falling screw left the bottom of the screen.</summary>
    public event Action? ScrewGone;

    /// <summary>The falling panel left the bottom of the screen.</summary>
    public event Action? PlateGone;

    public HatchStage(Form owner, float scale)
    {
        Owner = owner; // always above the overlay
        _scale = scale;
        // A bare, borderless window with no taskbar button.
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        _timer.Tick += (_, _) => Tick();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            // Layered (per-pixel alpha), always on top, never takes focus, no taskbar button.
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>
    /// Back on top of everything, the overlay and its board included: the hanging panel and its
    /// screw must never end up under the board. Cheap, so it's called whenever something moves.
    /// </summary>
    public void KeepAbove()
    {
        if (IsHandleCreated && Visible)
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>The bottom of the screen the overlay is on: loose parts fall past it and are gone.</summary>
    private float ScreenBottom => (Owner != null ? Screen.FromHandle(Owner.Handle) : Screen.PrimaryScreen)!.Bounds.Bottom;

    /// <summary>A screw came out at <paramref name="at"/> (screen pixels): it hops and drops.</summary>
    public void DropScrew(PointF at, float angle)
    {
        // A random sideways drift, so screws don't all fall straight down.
        float drift = (Random.Shared.NextSingle() - 0.5f) * 160 * _scale;
        _screws.Add(new FallingScrew(at, angle, drift, _scale));
        Start();
    }

    /// <summary>
    /// The panel now hangs on one screw. <paramref name="image"/> is the panel as it was (the stage
    /// owns it from here), <paramref name="topLeft"/> where it was on screen.
    /// </summary>
    public void Hang(Bitmap image, Point topLeft, PointF pivotInPlate, float pivotAngle)
    {
        // Swap in the new panel picture and start it swinging.
        _plateImage?.Dispose();
        _plateImage = image;
        _plate = new SwingingPlate(image.Size, topLeft, pivotInPlate, _scale);
        _pivotAngle = pivotAngle;
        _fade = 1;
        Start();
    }

    /// <summary>The screw it hangs on was turned again.</summary>
    public void TurnPivot(float angle)
    {
        _pivotAngle = angle;
        Start();
    }

    /// <summary>
    /// The panel moved to another corner: a hanging plate moves with it, by (<paramref name="dx"/>,
    /// <paramref name="dy"/>) pixels, still swinging. A falling one keeps falling where it is.
    /// </summary>
    public void MovePlate(int dx, int dy)
    {
        // Only a plate that's still hanging follows the panel.
        if (_plate is not { Falling: false }) return;
        _plate.MoveBy(dx, dy);
        Draw();
    }

    /// <summary>The last screw is out: the panel falls with the speed it had.</summary>
    public void DropPlate()
    {
        if (_plate == null) return;
        _plate.Drop();
        Start();
    }

    /// <summary>The switch was flipped: a hanging panel fades along with the board (0 gone, 1 solid).</summary>
    public void SetFade(float opacity)
    {
        // Skip tiny changes.
        if (Math.Abs(opacity - _fade) < 0.01f) return;
        _fade = opacity;
        if (_plate != null) Draw();
    }

    /// <summary>
    /// Ctrl+Alt+O hid the overlay: the stage goes too, everything on it held just as it is (a
    /// hanging panel mid-swing, a screw mid-fall), to carry on from there in <see cref="Resume"/>.
    /// </summary>
    public void Pause()
    {
        _timer.Stop();
        if (Visible) Hide();
    }

    /// <summary>The overlay is back: so is whatever was on the stage, moving again from where it stopped.</summary>
    public void Resume()
    {
        if (_plate == null && _screws.Count == 0) return;
        Start(); // the clock restarts here, so nothing jumps by the time it was hidden
    }

    /// <summary>Takes everything off the stage at once.</summary>
    public void Clear()
    {
        _timer.Stop();
        _screws.Clear();
        _plate = null;
        _plateImage?.Dispose();
        _plateImage = null;
        if (Visible) Hide();
    }

    private void Start()
    {
        // Start the clock from now, show the window, and start the frames.
        _lastTick = _clock.ElapsedMilliseconds;
        if (!Visible) Show();
        KeepAbove();
        _timer.Start();
        Draw();
    }

    private void Tick()
    {
        // Seconds since the last frame.
        long now = _clock.ElapsedMilliseconds;
        float dt = (now - _lastTick) / 1000f;
        _lastTick = now;

        // Move every screw; drop the ones that left the screen.
        float bottom = ScreenBottom;
        foreach (var s in _screws) s.Step(dt);
        if (_screws.RemoveAll(s => s.Gone(bottom)) > 0) ScrewGone?.Invoke();
        // Move the panel; drop it once it's gone.
        _plate?.Step(dt);
        if (_plate != null && _plate.Gone(bottom))
        {
            PlateGone?.Invoke();
            _plate = null;
            _plateImage?.Dispose();
            _plateImage = null;
        }

        // Nothing left moving: hide the stage.
        if (_plate == null && _screws.Count == 0) { Clear(); return; }
        Draw();
        if (_screws.Count == 0 && _plate is { AtRest: true }) _timer.Stop(); // hangs still: nothing to redo
    }

    /// <summary>Draws what is on stage into a window just big enough for it.</summary>
    private void Draw()
    {
        if (!IsHandleCreated) return;
        // Collect every point that has to fit in the window.
        var points = new List<PointF>();
        float pad = 12 * _scale;
        foreach (var s in _screws) points.Add(s.Position);
        if (_plate != null) points.AddRange(_plate.Corners());
        if (points.Count == 0) return;

        // The box around them, with some padding.
        var box = Rectangle.FromLTRB(
            (int)Math.Floor(points.Min(p => p.X) - pad), (int)Math.Floor(points.Min(p => p.Y) - pad),
            (int)Math.Ceiling(points.Max(p => p.X) + pad), (int)Math.Ceiling(points.Max(p => p.Y) + pad));
        // Kept inside the screen, every side: a panel swinging past the edge is cut off there. A
        // window mostly off the screen can stop being drawn over a full-screen game, so the panel
        // would vanish until it swung back.
        var screen = (Owner != null ? Screen.FromHandle(Owner.Handle) : Screen.PrimaryScreen)!.Bounds;
        box.Intersect(screen);
        if (box.Width <= 0 || box.Height <= 0) return;

        // Draw the frame on a transparent bitmap the size of the box.
        using var frame = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.TranslateTransform(-box.X, -box.Y);
            // The panel: rotate its picture about its centre, faded by _fade.
            if (_plate != null && _plateImage != null)
            {
                var c = _plate.Centre;
                var saved = g.Transform;
                g.TranslateTransform(c.X, c.Y);
                g.RotateTransform(_plate.Angle * 180 / MathF.PI);
                using (var alpha = new ImageAttributes())
                {
                    alpha.SetColorMatrix(new ColorMatrix { Matrix33 = _fade });
                    var size = _plate.Size;
                    g.DrawImage(_plateImage, new Rectangle((int)(-size.Width / 2), (int)(-size.Height / 2), (int)size.Width, (int)size.Height),
                        0, 0, _plateImage.Width, _plateImage.Height, GraphicsUnit.Pixel, alpha);
                }
                g.Transform = saved;
                // The screw it hangs on, drawn on top while it hangs.
                if (!_plate.Falling && _fade > 0.5f) OverlayPainter.DrawScrew(g, _plate.Pivot, _pivotAngle, OverlayPainter.Theme, _scale);
            }
            // The falling screws.
            foreach (var s in _screws) OverlayPainter.DrawScrew(g, s.Position, s.Angle, OverlayPainter.Theme, _scale);
        }
        // Put the frame on screen.
        _surface.Show(Handle, frame, box.Location);
    }

    // ---- the screw it hangs on is the only thing to click here ----

    private bool OverPivot()
    {
        // Only a hanging panel has a screw to click.
        if (_plate == null || _plate.Falling) return false;
        var m = MousePosition;
        // Within 9 pixels (scaled) of the pivot screw.
        float dx = m.X - _plate.Pivot.X, dy = m.Y - _plate.Pivot.Y, r = 9 * _scale;
        return dx * dx + dy * dy <= r * r;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        // A left click on the pivot screw.
        if (e.Button == MouseButtons.Left && OverPivot()) PivotClicked?.Invoke();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // Hand cursor over the screw.
        Cursor = OverPivot() ? Cursors.Hand : Cursors.Default;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEACTIVATE) { m.Result = MA_NOACTIVATE; return; } // never take focus from the game
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _surface.Dispose();
            _plateImage?.Dispose();
        }
        base.Dispose(disposing);
    }
}
