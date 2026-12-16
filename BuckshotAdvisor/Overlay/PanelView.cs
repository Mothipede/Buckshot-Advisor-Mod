namespace BuckshotAdvisor.Overlay;

/// <summary>
/// What the panel is showing: compact or expanded advice, the info text, or the minimized tab.
/// <see cref="Locked"/>: the plain compact panel with no buttons, which can't be clicked.
/// </summary>
internal readonly record struct PanelView(bool Expanded = false, bool Info = false, bool Minimized = false, bool Locked = false);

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
            return new PanelView(Locked: true);
        }
        if (_saved is not { } saved) return current;
        _saved = null;
        return saved;
    }
}
