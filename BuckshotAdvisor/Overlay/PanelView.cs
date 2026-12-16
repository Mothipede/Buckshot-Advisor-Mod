namespace BuckshotAdvisor.Overlay;

/// <summary>
/// What the panel is showing: compact or expanded advice, the info text, or the minimized tab.
/// <see cref="Locked"/>: the plain compact panel with no buttons, which can't be clicked.
/// </summary>
internal readonly record struct PanelView(bool Expanded = false, bool Info = false, bool Minimized = false, bool Locked = false);

/// <summary>
/// Flash moments (GOD, and "Lucky." / "Unlucky." after an unlikely shot): while the status is
/// exactly one of <see cref="FlashStatuses"/>, the panel is forced into the locked compact view;
/// the next message puts back the view the player had chosen.
/// No WinForms here, so the tests can use it.
/// </summary>
internal sealed class PanelViewLock
{
    public const string GodStatus = "GOD";

    /// <summary>The advisor's flash words (LiveMode.LuckyStatus / UnluckyStatus too).</summary>
    public static readonly IReadOnlySet<string> FlashStatuses = new HashSet<string> { GodStatus, "Lucky.", "Unlucky." };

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
