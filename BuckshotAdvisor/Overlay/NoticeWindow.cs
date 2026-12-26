using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// A pop-up put up by <see cref="OverlayForm"/>, one at a time: the game is newer than the mod (the
/// advisor sent {"type":"gameUpdated"}: the bridge found game scripts or fields missing, see
/// Core.Bridge.CompatMessage; <see cref="OverlayPainter.PaintGameUpdated"/>), a newer release of the mod is
/// out (<see cref="Core.Overlay.ModUpdate"/>; <see cref="OverlayPainter.PaintModOutdated"/>), or the advisor
/// crashed last time (<see cref="OverlayPainter.PaintCrashNotice"/>).
/// The bug report (<see cref="OverlayPainter.PaintBugReport"/>), which takes typing, and its question before
/// it closes (<see cref="OverlayPainter.PaintBugDiscard"/>) are apart from that queue, and so is the
/// question before the advisor closes (<see cref="OverlayPainter.PaintCloseAdvisor"/>).
/// The detailed stats window at the end of a match is too, with no buttons:
/// the panel's hide button closes it (<see cref="OverlayPainter.PaintMatchStats"/>). Its painter gives
/// hover zones instead (one per move on the trace and in the table): pointing at one repaints it with
/// that move's box. Only the zones it says are buttons (Taller/Shorter) take a click, and the window
/// stays open; the wheel scrolls its table.
/// It sits in the middle of the screen, over the game and the overlay, in the overlay's look, and
/// stays until the player clicks one of its buttons. Like the overlay it is a layered, topmost window
/// that never takes the focus from the game, and it hides and shows with the overlay
/// (OverlayForm.FollowWithPopup). It is drawn once per change; when it first shows (and when the stats
/// window comes back out of its tab) its screen switches on like the panel's does on a refresh (see
/// <see cref="RefreshJitter"/>).
/// </summary>
internal sealed class NoticeWindow : LayeredForm
{
    /// <summary>Paints the pop-up at a scale with the hovered button or zone (-1: none), giving each one's place.</summary>
    public delegate PanelImage Painter(int hover, float scale, out RectangleF[] buttons);

    // Draws the pop-up's content.
    private readonly Painter _paint;
    private readonly bool _zones; // the painter's places are hover zones, not buttons
    private RectangleF[] _buttons = []; // the buttons on the window, from the last paint
    // The button or zone under the mouse (-1: none).
    private int _hover = -1;
    private int _tip = -1; // the title-bar hover spot under the mouse, its box drawn over the frame, -1 for none

    /// <summary>The mouse moved onto another button or zone (-1: off them all).</summary>
    public event Action<int>? Hovered;
    /// <summary>The mouse came onto a title-bar hover spot (the version's update mark): its box shows.</summary>
    public event Action? TipEntered;

    /// <summary>The player clicked the button at this index; the window closes right after, unless it has zones.</summary>
    public event Action<int>? Clicked;

    /// <summary>
    /// A window that takes typing (see the constructor) got a character while it had the keyboard:
    /// letters as typed, and the control characters for Backspace ('\b'), Ctrl+Backspace, Enter ('\r') and Esc.
    /// </summary>
    public event Action<char>? Typed;
    /// <summary>
    /// A window that takes typing got a key that moves the caret while it had the keyboard: the
    /// arrows, Home, End and Delete, with Ctrl if held.
    /// </summary>
    public event Action<Keys>? CaretKey;
    private readonly bool _typing;
    private static readonly HashSet<Keys> CaretKeys = [Keys.Left, Keys.Right, Keys.Up, Keys.Down, Keys.Home, Keys.End, Keys.Delete];

    /// <summary>The cursor over a zone that isn't a button (null: the arrow), such as the I-beam over a box to type in.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<int, Cursor?>? ZoneCursor { get; init; }

    private readonly Func<int, bool> _isButton; // with zones: which of them are buttons to click
    private readonly Func<int, bool>? _wheel;   // with zones: scroll by a wheel turn; true when that changed anything
    private readonly bool _movable;              // can be dragged anywhere
    private readonly Func<int, bool> _isDragZone; // with zones: which of them are dragged in place (a scroll thumb), not clicked
    private readonly Action<int, Point, bool, float>? _dragZone; // the mouse at this point on that zone; true on the press; this window's scale
    private int _zoneDrag = -1;                    // the zone being dragged, while it is
    private Point? _at;                           // its top left once dragged; till then, the middle of the screen
    private int? _keptTop;                        // its top on another page (see TurnPage), instead of the middle
    private Point _dragMouse, _dragFrom;         // where the mouse went down, and where the window was
    private bool _pressed, _dragging;

    /// <param name="zones">True when what the painter gives are places to hover, not buttons to click.</param>
    /// <param name="isButton">With zones: which of them are buttons after all (the rest are only hovered).</param>
    /// <param name="wheel">With zones: the wheel turned by this much over the window; true when that changed what it shows.</param>
    /// <param name="movable">It can be dragged anywhere by any part that isn't a button; it opens in the middle of the screen.</param>
    /// <param name="isDragZone">With zones: which of them are dragged in place, like a scroll thumb, instead of clicked.</param>
    /// <param name="dragZone">
    /// Such a zone pressed (true) or dragged on (false) at a point on the window; it is painted again after.
    /// Gets this window's scale, which can differ from the panel's.
    /// </param>
    /// <param name="typing">
    /// A click on it takes the keyboard, and what is typed comes out of <see cref="Typed"/>: the bug report's box.
    /// </param>
    public NoticeWindow(string title, Painter paint, bool zones = false, Func<int, bool>? isButton = null, Func<int, bool>? wheel = null, bool movable = false,
        Func<int, bool>? isDragZone = null, Action<int, Point, bool, float>? dragZone = null, bool typing = false) : base(noActivateOnClick: false, takesKeyboard: typing)
    {
        _typing = typing;
        // Keep the callbacks and settings.
        _movable = movable;
        _isDragZone = isDragZone ?? (_ => false);
        _dragZone = dragZone;
        _paint = paint;
        _zones = zones;
        // Each tick redraws the frame (flicker and scan bar); in performance mode, at rest, only if it has to move.
        _timer.Tick += (_, _) => NextFrame();
        _isButton = isButton ?? (_ => false);
        _wheel = wheel;
        Text = $"Buckshot Advisor: {title}";
    }

    // The display's scale (1 at 96 dpi), times the window's own zoom.
    private float DpiScale => Math.Max(1f, DeviceDpi / 96f) * Zoom;

    /// <summary>
    /// Draws the whole window this much bigger than the display's scale (1: as is): its content, frame,
    /// tips and hit areas all together, so they stay lined up.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public float Zoom { get; init; } = 1f;

    /// <summary>
    /// Which buttons get the hover glow outside performance mode (see <see cref="HoverGlow{T}"/>) instead of
    /// being painted lit. Null: every button (on a window with zones, the ones <c>isButton</c> names).
    /// In performance mode, and on a tab, the button under the mouse is just painted lit.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<int, bool>? GlowsOnHover { get; init; }

    // The hover glows, outside performance mode.
    private readonly HoverGlow<int> _glow = new();

    /// <summary>Whether <paramref name="button"/> glows under the mouse rather than being painted lit.</summary>
    private bool Glows(int button) =>
        !OverlayForm.Performance && button >= 0 && _content is not { Tab: true } && (GlowsOnHover ?? (i => !_zones || _isButton(i)))(button);

    /// <summary>The screen area it opens in the middle of, until dragged. Null: the main screen.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<Rectangle>? HomeArea { get; init; }

    // The panel's old-screen look, on the pop-up too: the text flickers a little and the scan bar
    // runs down the screen, at the panel's rest frame rate (performance mode: neither, see NextFrame).
    // Only the frame is put together each tick: the content is painted again on a change, and the
    // frame and screen once per size and theme. Frame times are the panel's (see
    // OverlayForm.TransitionFrameMs and RestFrameMs): smooth while the screen switches on.
    private static readonly float[] ScrewAngles = [35, 110, 160, 70]; // for show: these screws don't turn
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = OverlayForm.RestFrameMs };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private PanelImage? _content;  // from the last paint
    private Bitmap? _chrome, _frame; // frame and screen; the frame put together each tick, reused
    private long _fadeInStart = -1_000_000;
    // The screen switching on, and when it started (none: it is on).
    private RefreshJitter? _refresh;
    private long _refreshStart;
    private Point? _presentedAt; // where the last frame went
    private bool _otherPage;   // the next paint is another page: the screen switches on again
    private bool _shownBefore; // only its first show switches the screen on, not each time it follows the overlay back

    /// <summary>Paints the content again (hover, scroll, size or theme changed) and shows it.</summary>
    public void Repaint()
    {
        if (!IsHandleCreated || !Visible) return; // drawn when shown
        // Paint the content again, and rebuild the frame if the size changed.
        bool wasTab = _content?.Tab ?? false;
        _content?.Dispose();
        _content = _paint(Glows(_hover) ? -1 : _hover, DpiScale, out _buttons); // a glowing button is lit over the frame instead
        if (_chrome?.Size != _content.Size) DropFrames();
        // The screen switches on at the first show, into or out of its tab (the tab only glows) and on another page.
        if (!_shownBefore || wasTab != _content.Tab || _otherPage) StartRefresh();
        _otherPage = false;
        _shownBefore = true;
        Present();
    }

    /// <summary>
    /// What it shows next is another page (the stats window's info page), or with <paramref name="away"/> false
    /// the first one again: its screen switches on again with the next paint. A window in the middle of the
    /// screen keeps its top where it is while away, so the button that turned the page stays under the mouse.
    /// </summary>
    public void TurnPage(bool away)
    {
        _otherPage = true;
        _keptTop = away && _content != null ? Place(_content.Size).Y : null;
    }

    /// <summary>
    /// The theme changed (cheat mode on or off): the pop-up is painted in its new colours and fades
    /// in out of the dark, like the panel after the switch (in performance mode, it's just there).
    /// </summary>
    public void Retheme()
    {
        DropFrames();
        _fadeInStart = _clock.ElapsedMilliseconds;
        Repaint();
    }

    /// <summary>The screen switches on from now, planned for the content's size.</summary>
    private void StartRefresh()
    {
        if (_content == null || OverlayForm.Performance) return; // performance mode: it just appears
        _refreshStart = _clock.ElapsedMilliseconds;
        _refresh = RefreshJitter.Plan(_content.Size.Height, 3 * DpiScale, DpiScale, Random.Shared);
        _timer.Interval = OverlayForm.TransitionFrameMs;
    }

    /// <summary>The screen is on: no more refresh, back to the rest frame rate.</summary>
    private void StopRefresh()
    {
        _refresh = null;
        _timer.Interval = OverlayForm.RestFrameMs;
    }

    /// <summary>Performance mode went on or off (Ctrl+Alt+E): the frames carry on at the new mode's pace.</summary>
    public void ModeChanged()
    {
        _glow.Clear();
        _timer.Interval = _refresh != null ? OverlayForm.TransitionFrameMs : OverlayForm.RestFrameMs;
        Repaint(); // the button under the mouse is painted lit in performance mode, and glows outside it
        if (Glows(_hover)) _glow.Hover(_hover, _clock.ElapsedMilliseconds);
    }

    /// <summary>
    /// A tick: the next frame. In performance mode nothing moves at rest, so it is only drawn while the
    /// screen switches on, or when the window has to go somewhere else.
    /// </summary>
    private void NextFrame()
    {
        bool still = OverlayForm.Performance && _refresh == null;
        if (still && _content != null && _presentedAt == Place(_content.Size)) return;
        Present();
        // Smooth frames while the screen switches on or a button glows; otherwise the rest pace.
        _timer.Interval = _refresh != null || _glow.Active ? OverlayForm.TransitionFrameMs : OverlayForm.RestFrameMs;
    }

    private void DropFrames()
    {
        _chrome?.Dispose();
        _frame?.Dispose();
        _chrome = _frame = null;
    }

    /// <summary>
    /// One frame: the frame and screen, the content at this tick's flicker, the scan bar; in the
    /// middle of the screen's working area, or where it was dragged to. A tab (the minimized stats
    /// window) is drawn like the panel's tab: slim frame, no flicker or scan bar, its "click to open" pulsing.
    /// </summary>
    private void Present()
    {
        if (_content == null || !IsHandleCreated || !Visible) return;
        var size = _content.Size;
        // The frame and screen, drawn once per size.
        if (_chrome == null)
        {
            _chrome = OverlayPainter.Blank(size.Width, size.Height, out var cg);
            using (cg) OverlayPainter.DrawChrome(cg, size, _content.Tab, DpiScale, screwAngles: ScrewAngles);
        }
        _frame ??= new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        // Each frame: the frame, then the content, then the hover box and scan bar.
        using (var g = Graphics.FromImage(_frame))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImageUnscaled(_chrome, 0, 0);
            g.CompositingMode = CompositingMode.SourceOver;
            // How far the screen is through switching on, and its glow.
            long t = _clock.ElapsedMilliseconds - _refreshStart;
            var refresh = _refresh;
            float glow = refresh != null ? RefreshJitter.Glow(t) : 0;
            // A minimized tab: content as is, with its pulsing hint.
            if (_content.Tab)
            {
                g.DrawImageUnscaled(_content.Content, 0, 0);
                if (_content.Hint is { } hint) OverlayPainter.DrawTabHint(g, hint, OverlayForm.TabPulse(), DpiScale);
                // As it appears, the refresh's glow only: the tab is too small for the jitter and the lines.
                var screen = Rectangle.Round(OverlayPainter.ScreenRect(size, true, DpiScale));
                if (glow > 0) RefreshEffect.DrawBloom(_frame, g, screen, OverlayPainter.ScreenRadius(screen, DpiScale), glow);
                if (refresh != null && refresh.Done(t)) StopRefresh();
            }
            else
            {
                // Otherwise the content flickers a little, like an old screen.
                using var fade = new ImageAttributes();
                fade.SetColorMatrix(new ColorMatrix { Matrix33 = OverlayForm.NextFlicker() });
                g.DrawImage(_content.Content, new Rectangle(Point.Empty, size), 0, 0, size.Width, size.Height, GraphicsUnit.Pixel, fade);
                var screen = OverlayPainter.ScreenRect(size, false, DpiScale);
                // While the screen switches on: its glow.
                if (glow > 0) RefreshEffect.DrawBloom(_frame, g, Rectangle.Round(screen), OverlayPainter.ScreenRadius(screen, DpiScale), glow);
                // The buttons glowing under the mouse, or fading after it.
                _glow.Advance(_clock.ElapsedMilliseconds);
                foreach (var (button, amount) in _glow.Glowing)
                    if (button < _buttons.Length) OverlayPainter.DrawHoverLift(g, _buttons[button], amount, DpiScale);
                // The hover box, only once the screen has settled.
                if (_tip >= 0 && _tip < _content.Tips.Count && (refresh?.Settled(t) ?? true))
                    OverlayPainter.DrawHoverTip(g, _content.Tips[_tip].Box, _content.Tips[_tip], screen, DpiScale);
                if (!OverlayForm.Performance) OverlayPainter.DrawScanBar(g, screen, (float)(_clock.Elapsed.TotalSeconds / OverlayForm.ScanBarSeconds % 1.0), DpiScale);
                if (refresh != null && !refresh.Done(t)) RefreshEffect.Apply(_frame, g, screen, refresh, t, DpiScale);
                else if (refresh != null) StopRefresh();
            }
        }
        var at = Place(size);
        _presentedAt = at;
        // Fade in from dark after a theme change (in performance mode, it's just there).
        float light = OverlayForm.Performance ? 1 : Math.Clamp((_clock.ElapsedMilliseconds - _fadeInStart) / (float)OverlayForm.FadeInMs, 0, 1);
        if (light < 1)
        {
            using var dark = OverlayForm.Darken(_frame, RefreshJitter.Ease(light)); // eases out, like the panel's
            Surface.Show(Handle, dark, at);
        }
        else Surface.Show(Handle, _frame, at);
    }

    /// <summary>Where the window goes: the middle of the screen, or where it was dragged, kept on the screens.</summary>
    private Point Place(Size size)
    {
        if (_at is not { } at)
        {
            // Not dragged yet: centre it on the game's screen (or the main one).
            var area = HomeArea?.Invoke() ?? (Screen.PrimaryScreen ?? Screen.FromHandle(Handle)).WorkingArea;
            int top = _keptTop is { } kept ? Math.Max(area.Top, Math.Min(kept, area.Bottom - size.Height)) : area.Top + (area.Height - size.Height) / 2;
            return new Point(area.Left + (area.Width - size.Width) / 2, top);
        }
        // Dragged: keep it on the screens.
        var all = SystemInformation.VirtualScreen;
        return new Point(Math.Clamp(at.X, all.Left, Math.Max(all.Left, all.Right - size.Width)), Math.Clamp(at.Y, all.Top, Math.Max(all.Top, all.Bottom - size.Height)));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        // Pressing a drag zone (the scroll thumb) drags it in place.
        if (e.Button == MouseButtons.Left && _zones && _dragZone != null && ButtonAt(e.Location) is var zone && zone >= 0 && _isDragZone(zone))
        {
            _zoneDrag = zone; // dragged in place, not a window move
            _dragZone(zone, e.Location, true, DpiScale);
            Repaint();
            return;
        }
        // Otherwise, a movable window starts a possible drag.
        if (!_movable || e.Button != MouseButtons.Left || _content == null) return;
        _pressed = true;
        _dragging = false;
        _dragMouse = MousePosition;
        _dragFrom = Place(_content.Size);
    }

    // Covers the first show too. Hidden, the frames stop and the content and frames are let go.
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        // Shown: paint and start the frames.
        if (Visible) { Repaint(); _timer.Start(); return; }
        _timer.Stop();
        // Back to nothing lit, held or dragged when it shows again: the mouse up may never come.
        _tip = -1;
        _pressed = _dragging = false;
        _zoneDrag = -1;
        if (_hover >= 0) { _hover = -1; Hovered?.Invoke(-1); }
        _glow.Clear();
        _content?.Dispose();
        _content = null;
        DropFrames();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true; // don't let WinForms resize us; we repaint at the new scale instead
        base.OnDpiChanged(e);
        Repaint();
    }

    /// <summary>The button under <paramref name="p"/>, with a little slack around each like the overlay's buttons; -1 for none.</summary>
    private int ButtonAt(Point p)
    {
        // Find the first button or zone that holds the point.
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
        // Dragging a scroll thumb: move it and repaint.
        if (_zoneDrag >= 0)
        {
            _dragZone?.Invoke(_zoneDrag, e.Location, false, DpiScale);
            Repaint();
            return;
        }
        if (_pressed && _content != null)
        {
            // A drag starts once the mouse has moved a few pixels, so a click on a button stays a click.
            var mouse = MousePosition;
            int dx = mouse.X - _dragMouse.X, dy = mouse.Y - _dragMouse.Y;
            if (!_dragging && Math.Abs(dx) + Math.Abs(dy) >= 4 * DpiScale) _dragging = true;
            if (_dragging)
            {
                _at = new Point(_dragFrom.X + dx, _dragFrom.Y + dy);
                _at = Place(_content.Size); // kept on the screens
                Present();
                return;
            }
        }
        // Show or hide the title-bar hover box.
        int tip = TipAt(e.Location);
        if (tip != _tip)
        {
            _tip = tip;
            if (tip >= 0) TipEntered?.Invoke();
            Present();
        }
        // Hand cursor over anything clickable; repaint when the hovered item changes.
        int hover = ButtonAt(e.Location);
        Cursor = hover >= 0 && (!_zones || _isButton(hover)) ? Cursors.Hand : (hover >= 0 ? ZoneCursor?.Invoke(hover) : null) ?? Cursors.Default;
        SetHover(hover);
    }

    /// <summary>Another button or zone under the mouse (-1: none): said, and painted lit.</summary>
    private void SetHover(int hover)
    {
        if (hover == _hover) return;
        _hover = hover;
        // Outside performance mode a button glows, and the one left behind fades: smooth frames till they're done.
        if (Glows(hover)) _glow.Hover(hover, _clock.ElapsedMilliseconds);
        else _glow.Leave();
        if (_glow.Active) _timer.Interval = OverlayForm.TransitionFrameMs;
        Hovered?.Invoke(hover);
        Repaint();
    }

    /// <summary>
    /// The wheel, for a window with zones: scrolls what it shows, then finds what is under the mouse
    /// now that the zones moved. Windows sends it to the window under the mouse, so it never needs the focus.
    /// </summary>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        // Only windows with a scroll handler; repaint if it scrolled.
        if (_wheel == null || !_wheel(e.Delta)) return;
        Repaint();
        Rehover();
    }

    /// <summary>After the zones moved under a still mouse: hover what is under it now.</summary>
    public void Rehover()
    {
        // Find what's under the mouse now.
        SetHover(ButtonAt(PointToClient(MousePosition)));
    }

    /// <summary>The title-bar hover spot under <paramref name="p"/> (window pixels), or -1. The title bar never scrolls.</summary>
    private int TipAt(Point p)
    {
        if (_content == null || _content.Tab) return -1;
        // Only the title bar's hover spots count.
        for (int i = 0; i < _content.Tips.Count; i++)
            if (_content.Tips[i].Header && _content.Tips[i].Box.Contains(p)) return i;
        return -1;
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (!_typing) return;
        e.Handled = true;
        Typed?.Invoke(e.KeyChar);
    }

    // The keys that move the caret never reach OnKeyPress (they make no character), and a form
    // would take the arrows to move between its controls: catch them first.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_typing && CaretKeys.Contains(keyData & Keys.KeyCode) && (keyData & Keys.Alt) == 0)
        {
            CaretKey?.Invoke(keyData);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        // The mouse left: clear the hover box and the hovered item.
        if (_tip >= 0) { _tip = -1; Present(); }
        SetHover(-1);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        // End any drag; a drag isn't a click.
        bool dragged = _dragging || _zoneDrag >= 0;
        _pressed = _dragging = false;
        _zoneDrag = -1;
        if (dragged) { Rehover(); return; } // a drag isn't a click
        // Left click on a real button: report it.
        int at = e.Button == MouseButtons.Left ? ButtonAt(e.Location) : -1;
        if (at < 0 || (_zones && !_isButton(at))) return;
        Clicked?.Invoke(at);
        if (!_zones) { Close(); return; }
        Repaint(); // a button on a window with zones changes it, and it stays
        Rehover();
    }

    protected override void Dispose(bool disposing)
    {
        // Free the timer, the content and the frames.
        if (disposing)
        {
            _timer.Dispose();
            _content?.Dispose();
            DropFrames();
        }
        base.Dispose(disposing);
    }
}
