namespace BuckshotAdvisor.Core;

/// <summary>
/// Finds the moves that win this load for sure whatever the shells are and however well the dealer plays
/// (<see cref="DealerModel.Perfect"/>). It asks only "sure or not", never how likely, so one bad outcome
/// settles a move and it looks at far fewer positions than <see cref="Solver"/> would.
/// </summary>
public sealed class SureWins
{
    // Gives up past this many positions, a fraction of a second. A count, not a clock: the same table
    // then always gets the same advice.
    private const int MaxPositions = 200_000;

    private readonly Dictionary<UInt128, bool> _known = [];
    private readonly SearchPool _pool = new();

    /// <summary>The moves among <paramref name="moves"/> that win for sure, or null when it gave up. <paramref name="s"/> is normalised.</summary>
    public HashSet<Move>? Among(GameState s, IReadOnlySet<Move> moves)
    {
        var sure = new HashSet<Move>();
        foreach (var m in Solver.LegalMoves(s, forceObvious: false))
            if (moves.Contains(m) && Wins(s, m)) sure.Add(m);
        return _known.Count > MaxPositions ? null : sure;
    }

    // Whether every outcome of the move wins for sure.
    private bool Wins(GameState s, Move m)
    {
        var mark = _pool.Used;
        Rules.Apply(s, m, _pool);
        bool all = true;
        for (int i = mark.Outcomes, end = _pool.Outcomes.Count; i < end && all; i++)
            all = _pool.Outcomes[i].P <= 0 || Wins(_pool.Outcomes[i].S);
        _pool.Release(mark);
        return all;
    }

    private bool Wins(GameState s)
    {
        if (s.PlayerHp <= 0) return false;
        if (s.DealerHp <= 0) return true;
        // Nothing is sure once the gun is reloaded.
        if (s.Remaining == 0 || _known.Count > MaxPositions) return false;
        var key = s.Key();
        if (_known.TryGetValue(key, out bool wins)) return wins;

        // The player needs one move that wins, the dealer one that doesn't.
        bool player = s.Turn == Side.Player;
        wins = !player;
        var moves = _pool.Moves;
        int first = moves.Count;
        Solver.AddLegalMoves(s, moves, forceObvious: true);
        for (int i = first, end = moves.Count; i < end && wins != player; i++) wins = Wins(s, moves[i]);
        moves.RemoveRange(first, moves.Count - first);
        _known[key] = wins;
        return wins;
    }
}
