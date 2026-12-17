namespace BuckshotAdvisor.Overlay;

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
/// The info button blooms in and out a few times when the reasons for a new best move arrive, a
/// quiet hint that they are behind it: a soft swell and fade, a pause, again, until clicked.
/// Times are in milliseconds on any steady clock. No WinForms here, so the tests can use it.
/// </summary>
internal sealed class InfoBloom
{
    public const int PulseMs = 1100, PauseMs = 2000, DelayMs = 300; // the delay lets the new advice print in first

    private string? _headline;
    private long _start = -1;

    /// <summary>
    /// A new advice is on screen. It doesn't bloom by itself (its reasons come a moment later, see
    /// <see cref="OnReasons"/>), but a bloom for another move stops: those reasons are gone.
    /// </summary>
    public void OnNewAdvice(string headline)
    {
        if (headline != _headline) _start = -1;
    }

    /// <summary>
    /// The reasons for the advice on screen arrived, so the info view now says more than its usual
    /// help: blooms if the move differs from the last one that had reasons.
    /// <paramref name="quiet"/> (the info view is open already) only notes the move.
    /// </summary>
    public void OnReasons(string headline, long now, bool quiet = false)
    {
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
        long t = now - _start - DelayMs;
        if (t < 0) return 0;
        long c = t % (PulseMs + PauseMs);
        if (c >= PulseMs) return 0; // resting between blooms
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
        if (status != null && FlashStatuses.Contains(status))
        {
            _saved ??= current;
            return new PanelView(Locked: true, Blind: current.Blind);
        }
        if (_saved is not { } saved) return current;
        _saved = null;
        return saved;
    }
}
