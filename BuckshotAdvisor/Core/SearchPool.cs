namespace BuckshotAdvisor.Core;

/// <summary>
/// Positions and lists the search reuses instead of making new ones for every move it tries. It works as a
/// stack: note <see cref="Used"/>, let <see cref="Rules"/> add the outcomes of a move, and hand everything
/// back with <see cref="Release"/> once they are valued. A search that touches the same little memory over
/// and over is several times faster than one that keeps reaching for fresh memory.
/// </summary>
internal sealed class SearchPool
{
    /// <summary>Outcomes of the moves being valued, the deepest move's last.</summary>
    public readonly List<(double P, GameState S)> Outcomes = [];
    /// <summary>Moves still to try, the deepest position's last.</summary>
    public readonly List<Move> Moves = [];

    private readonly List<GameState> _states = [];
    private readonly List<int[]> _items = [];
    // Per place in the stack one array for each number of shells, made when first needed.
    private readonly List<ShellKnowledge[]?[]> _known = [];
    private int _statesUsed, _itemsUsed, _knownUsed;

    private const int MaxShells = 8;

    /// <summary>How much of everything is in use.</summary>
    public readonly record struct Mark(int Outcomes, int States, int Items, int Known);

    public Mark Used => new(Outcomes.Count, _statesUsed, _itemsUsed, _knownUsed);

    /// <summary>Takes back everything handed out since <paramref name="mark"/>.</summary>
    public void Release(Mark mark)
    {
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(Outcomes, mark.Outcomes);
        (_statesUsed, _itemsUsed, _knownUsed) = (mark.States, mark.Items, mark.Known);
    }

    /// <summary>Takes back everything, also what a search that ran out of time left behind.</summary>
    public void Reset()
    {
        Release(default);
        Moves.Clear();
    }

    /// <summary>A copy of <paramref name="s"/> that shares its arrays: <see cref="Copy(int[])"/> one before changing it.</summary>
    public GameState Copy(GameState s)
    {
        if (_statesUsed == _states.Count) _states.Add(new GameState());
        var copy = _states[_statesUsed++];
        copy.CopyFrom(s);
        return copy;
    }

    /// <summary>A copy of an item tray.</summary>
    public int[] Copy(int[] items)
    {
        if (_itemsUsed == _items.Count) _items.Add(new int[GameState.ItemKinds]);
        var copy = _items[_itemsUsed++];
        items.AsSpan().CopyTo(copy);
        return copy;
    }

    /// <summary>A copy of what is known about the shells.</summary>
    public ShellKnowledge[] Copy(ReadOnlySpan<ShellKnowledge> known)
    {
        if (known.Length == 0) return [];
        if (known.Length > MaxShells) return known.ToArray();
        if (_knownUsed == _known.Count) _known.Add(new ShellKnowledge[]?[MaxShells + 1]);
        var copy = _known[_knownUsed++][known.Length] ??= new ShellKnowledge[known.Length];
        known.CopyTo(copy);
        return copy;
    }
}
