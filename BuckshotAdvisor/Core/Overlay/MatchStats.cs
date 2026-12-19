namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// One of the player's moves in the match just ended, as the detailed stats window lists it: what
/// the advice was, whether the player followed it, any luck on the shots that came after, and the
/// player's win chance at that move (<see cref="Before"/>) and at their next one, or 0 or 1 when the
/// round ended first (<see cref="After"/>), and whether blind mode and cheat mode were on when they played it.
/// Chances run 0 to 1.
/// </summary>
public sealed record MoveStat(string Advice, bool Followed, double Before, double After, string? Luck = null, bool Blind = false, bool Cheat = false)
{
    /// <summary>How much the win chance moved from this move to the next: ignoring the advice and bad luck pull it down.</summary>
    public double Change => After - Before;
}

/// <summary>
/// The moves of one match, for the detailed stats window at its end. Only the match just played:
/// nothing is kept once the next one starts, and nothing is written to disk.
/// </summary>
public sealed record MatchStats(IReadOnlyList<MoveStat> Moves)
{
    /// <summary>
    /// The points of the trace, in order: each move's chance, then where the round ended (or the next
    /// round started) wherever that isn't the next move's chance. Each point has the move it belongs to.
    /// </summary>
    public IReadOnlyList<(int Move, double Chance)> Trace()
    {
        var points = new List<(int, double)>();
        for (int i = 0; i < Moves.Count; i++)
        {
            // Where this move started.
            points.Add((i, Moves[i].Before));
            // Does the next move start exactly where this one ended?
            bool joins = i + 1 < Moves.Count && Math.Abs(Moves[i + 1].Before - Moves[i].After) < 1e-9;
            // If not, add the end point too.
            if (!joins) points.Add((i + 1, Moves[i].After));
        }
        return points;
    }
}
