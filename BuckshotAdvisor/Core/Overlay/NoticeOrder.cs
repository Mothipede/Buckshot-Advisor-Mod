namespace BuckshotAdvisor.Core.Overlay;

/// <summary>The overlay's pop-ups, in the order they go up when several are waiting.</summary>
public enum NoticeKind
{
    /// <summary>A newer release of the mod is out (<see cref="ModUpdate"/>): first.</summary>
    ModUpdate,
    /// <summary>The last session crashed (<see cref="CrashLog"/>): after the mod update, which may already fix it.</summary>
    Crash,
    /// <summary>The game is newer than the mod (the bridge's CompatMessage): last.</summary>
    GameUpdated,
}

/// <summary>
/// Which pop-up goes up next. One at a time: the caller asks only when none is on screen. Nothing
/// goes up until the start-up release check has finished (<see cref="CheckDone"/>), so a game
/// warning that arrives first waits for it, and the mod-update pop-up always comes before the game
/// warning, with the crash pop-up between them. The check gives up after a few seconds, so the
/// warning is never held for long.
/// </summary>
public sealed class NoticeOrder<T>
{
    // Pop-ups waiting to be shown, with their kind.
    private readonly List<(NoticeKind Kind, T Item)> _waiting = [];

    /// <summary>The release check has answered, failed or timed out.</summary>
    public bool CheckDone { get; set; }

    /// <summary>Pop-ups waiting their turn.</summary>
    public int Count => _waiting.Count;

    // Queues a pop-up.
    public void Add(NoticeKind kind, T item) => _waiting.Add((kind, item));

    // Forgets all waiting pop-ups.
    public void Clear() => _waiting.Clear();

    /// <summary>The next pop-up to put up, by <see cref="NoticeKind"/> order; none until the check is done.</summary>
    public bool TryNext(out T item)
    {
        item = default!;
        if (!CheckDone || _waiting.Count == 0) return false;
        // Find the waiting pop-up with the earliest kind.
        int at = 0;
        for (int i = 1; i < _waiting.Count; i++)
            if (_waiting[i].Kind < _waiting[at].Kind) at = i;
        // Take it out of the queue and hand it back.
        item = _waiting[at].Item;
        _waiting.RemoveAt(at);
        return true;
    }
}
