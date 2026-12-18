using System.Drawing;

namespace BuckshotAdvisor.Overlay;

/// <summary>The panel's title-bar buttons.</summary>
internal enum PanelButton { Info, Blind, Expand, Minimize, Mute }

/// <summary>
/// What the panel is showing: compact or expanded advice, the info text, or the minimized tab.
/// <see cref="Locked"/>: the plain compact panel with no buttons, which can't be clicked.
/// <see cref="Blind"/>: blind mode (the eye button), which hides the moves and keeps the odds.
/// </summary>
internal readonly record struct PanelView(bool Expanded = false, bool Info = false, bool Minimized = false, bool Locked = false, bool Blind = false)
{
    /// <summary>
    /// Set by the painter when no advice is up (a status line, the recap): the expand button is
    /// dulled like in blind mode, since there are no other moves to show.
    /// </summary>
    public bool NoMoves { get; init; }

    /// <summary>
    /// Set by the form while the end-of-match recap is up: blind mode and expand are frozen as they
    /// were, dulled and unclickable, until the next game, the menu or a Double or Nothing run.
    /// </summary>
    public bool AtRecap { get; init; }

    /// <summary>Set by the form: every sound of the mod is off (the speaker button), drawn with a cross.</summary>
    public bool Muted { get; init; }

    /// <summary>Whether <paramref name="button"/> is dulled and can't be clicked in this view.</summary>
    public bool IsOff(PanelButton button) => button switch
    {
        PanelButton.Expand => Blind || NoMoves || AtRecap, // blind hides the moves; with none up there are none to add
        PanelButton.Blind => AtRecap,                     // the match is over: keep whatever it was played with
        _ => false,
    };

    /// <summary>
    /// The eye button: blind mode on or off. Either way the panel ends up compact, since the
    /// expanded view only adds moves and the expand button is off while blind.
    /// </summary>
    public PanelView ToggleBlind() => this with { Blind = !Blind, Expanded = false };
}

/// <summary>
/// A panel taller than the room on screen: the window is cut to fit and the rest scrolls with the
/// mouse wheel. All in pixels. No WinForms here, so the tests can use it.
/// </summary>
internal static class PanelScroll
{
    /// <summary>One notch of a mouse wheel, as Windows reports it.</summary>
    public const int WheelNotch = 120;

    /// <summary>How tall the window is: the whole panel if it fits, never less than <paramref name="minimum"/>.</summary>
    public static int VisibleHeight(int panelHeight, int room, int minimum) =>
        Math.Min(panelHeight, Math.Max(minimum, room));

    /// <summary>How far the panel can scroll: 0 when it fits.</summary>
    public static int Max(int panelHeight, int visibleHeight) => Math.Max(0, panelHeight - visibleHeight);

    /// <summary>
    /// The scroll after a wheel turn of <paramref name="wheelDelta"/> (positive is away from the
    /// player: back up), <paramref name="step"/> pixels a notch, kept within 0 to <paramref name="max"/>.
    /// </summary>
    public static int Wheel(int scroll, int wheelDelta, float step, int max) =>
        Math.Clamp(scroll - (int)Math.Round(step * wheelDelta / WheelNotch), 0, Math.Max(0, max));
}

/// <summary>
/// The slim scroll thumb at the right of a scrolled area, and dragging it with the mouse (for anyone
/// without a working wheel). <c>from</c> and <c>to</c> run 0 to 1 over the whole content; the thumb
/// runs from <c>top</c> to the area's bottom. All in pixels, times <c>scale</c> for the 96-dpi sizes.
/// No WinForms here, so the tests can use it.
/// </summary>
internal static class ScrollThumb
{
    // Thumb width, inset from the edge, shortest length, and how wide a strip catches the mouse (96-dpi pixels).
    public const float Width96 = 3, Inset96 = 2, MinLength96 = 8, Grab96 = 14;

    // Height the thumb can run in.
    private static float Track(RectangleF area, float top, float scale) => area.Bottom - top - 2 * Inset96 * scale;

    /// <summary>The thumb's length: its share of the track, but never under the minimum (a long table or panel).</summary>
    private static float Length(float track, float span, float scale) => Math.Max(MinLength96 * scale, span * track);

    /// <summary>
    /// How far the thumb's top moves from one end to the other: the track less the thumb. When the
    /// minimum length makes the thumb longer than its share, that much less, so it never runs past the bottom.
    /// </summary>
    private static float Travel(float track, float span, float scale) => Math.Max(0, track - Length(track, span, scale));

    /// <summary>Where the thumb is drawn; empty when there is no room for it.</summary>
    public static RectangleF Rect(RectangleF area, float top, float from, float to, float scale)
    {
        // No room for a thumb.
        float track = Track(area, top, scale);
        if (track <= 0) return RectangleF.Empty;
        float w = Width96 * scale, span = to - from, rest = 1 - span; // rest: how far the content scrolls, 0 to 1
        float at = rest > 0 ? from / rest * Travel(track, span, scale) : 0;
        return new RectangleF(area.Right - w - Inset96 * scale, top + Inset96 * scale + at, w, Length(track, span, scale));
    }

    /// <summary>True when <paramref name="p"/> is on the strip the thumb runs in: wider than the thumb, so it is easy to catch.</summary>
    public static bool InStrip(PointF p, RectangleF area, float top, float scale) =>
        p.X >= area.Right - Grab96 * scale && p.X <= area.Right && p.Y >= top && p.Y <= area.Bottom;

    /// <summary>
    /// Where the mouse holds the thumb, from its top, when pressed at <paramref name="y"/>: where it
    /// was caught, or its middle when the press was beside it (the thumb jumps there).
    /// </summary>
    public static float Grab(float y, RectangleF thumb) => y >= thumb.Top && y <= thumb.Bottom ? y - thumb.Top : thumb.Height / 2;

    /// <summary>
    /// The <c>from</c> (0 to 1, not clamped) with the thumb held <paramref name="grab"/> below its top
    /// at <paramref name="y"/>; <paramref name="span"/> is the part in view (<c>to - from</c>), which sets the thumb's length. The reverse of <see cref="Rect"/>.
    /// </summary>
    public static float FromAt(float y, float grab, RectangleF area, float top, float span, float scale)
    {
        // Same maths as Rect, run backwards.
        float track = Track(area, top, scale);
        float travel = track <= 0 ? 0 : Travel(track, span, scale);
        return travel <= 0 ? 0 : (y - grab - top - Inset96 * scale) / travel * (1 - span);
    }
}

/// <summary>
/// The info button blooms in and out a few times when the reasons for a new best move arrive, a
/// quiet hint that they are behind it: a soft swell and fade, a pause, again, until clicked.
/// Times are in milliseconds on any steady clock. No WinForms here, so the tests can use it.
/// </summary>
internal sealed class InfoBloom
{
    public const int PulseMs = 1100, PauseMs = 2000, DelayMs = 300; // the delay lets the new advice print in first

    // The move whose reasons last arrived, and when its bloom started (-1: not blooming).
    private string? _headline;
    private long _start = -1;

    /// <summary>
    /// A new advice is on screen. It doesn't bloom by itself (its reasons come a moment later, see
    /// <see cref="OnReasons"/>), but a bloom for another move stops: those reasons are gone.
    /// </summary>
    public void OnNewAdvice(string headline)
    {
        // A different move: the old bloom no longer applies.
        if (headline != _headline) _start = -1;
    }

    /// <summary>
    /// The reasons for the advice on screen arrived, so the info view now says more than its usual
    /// help: blooms if the move differs from the last one that had reasons.
    /// <paramref name="quiet"/> (the info view is open already) only notes the move.
    /// </summary>
    public void OnReasons(string headline, long now, bool quiet = false)
    {
        // Same move as before: nothing new to point at.
        if (headline == _headline) return;
        _headline = headline;
        _start = quiet ? -1 : now;
    }

    /// <summary>The player clicked the button: no need to point at it any more.</summary>
    public void Stop() => _start = -1;

    public bool Active => _start >= 0;

    /// <summary>How strongly it blooms right now, 0 to 1: each pulse swells and fades smoothly.</summary>
    public float Amount(long now)
    {
        if (!Active) return 0;
        // Time since the bloom started, after the short delay.
        long t = now - _start - DelayMs;
        if (t < 0) return 0;
        // Where we are in the pulse + pause cycle.
        long c = t % (PulseMs + PauseMs);
        if (c >= PulseMs) return 0; // resting between blooms
        // sin² gives a smooth swell and fade.
        double s = Math.Sin(Math.PI * c / PulseMs);
        return (float)(s * s);
    }
}

/// <summary>
/// The GOD moment: while the status is exactly one of <see cref="FlashStatuses"/>, the panel is
/// forced into the locked compact view; the next message puts back the view the player had chosen.
/// The luck flashes leave the panel and its buttons alone.
/// No WinForms here, so the tests can use it.
/// </summary>
internal sealed class PanelViewLock
{
    public const string GodStatus = "GOD";

    /// <summary>The statuses that lock the panel.</summary>
    public static readonly IReadOnlySet<string> FlashStatuses = new HashSet<string> { GodStatus };

    private PanelView? _saved;

    /// <summary>The view to use for a new message, given the one on screen now.</summary>
    public PanelView OnMessage(PanelView current, string? status)
    {
        // A locking status: remember the player's view and lock the panel.
        if (status != null && FlashStatuses.Contains(status))
        {
            _saved ??= current;
            return new PanelView(Locked: true, Blind: current.Blind);
        }
        // Nothing saved: keep the view as it is.
        if (_saved is not { } saved) return current;
        // Back to the view the player had.
        _saved = null;
        return saved;
    }
}

/// <summary>
/// A cue asked for before the game's volume is known, so it would play silent: held, and played when
/// the volume comes, unless that is more than <see cref="KeepMs"/> later and the moment has passed.
/// Times are in milliseconds on any steady clock. No WinForms here, so the tests can use it.
/// </summary>
internal sealed class EarlyCue
{
    public const int KeepMs = 10_000;

    private long _at = -1; // when it was asked for, -1 for none held

    // Holds a cue asked for at this time.
    public void Hold(long now) => _at = now;

    /// <summary>The volume came: true when the held cue should play now. Either way it is no longer held.</summary>
    public bool Release(long now)
    {
        // Play it only if it hasn't waited too long.
        bool play = _at >= 0 && now - _at <= KeepMs;
        _at = -1;
        return play;
    }
}
