using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Bench;

public enum MatchMode { Normal, DoubleOrNothing }

/// <summary>How one simulated match went.</summary>
public sealed record MatchResult(bool Won, int[] RoundAttempts, int[] RoundWins, int PlayerMoves);

/// <summary>
/// Plays whole matches: the player always takes the advisor's first pick, the dealer and the table are
/// <see cref="GameTable"/>'s.
///
/// Match set-up follows the game's scripts and its table scene:
/// <list type="bullet">
/// <item>Normal match: three rounds with fixed loads (<see cref="NormalLoads"/>). Round 1 at 2 HP with no
/// items, round 2 at 4 HP with 2 items a load, round 3 at 6 HP with 4 items a load and the defibrillator
/// wire cut at 2 HP or less. Losing round 1 or 2 just replays it (the defibrillator brings the player
/// back), so the match is decided in round 3.</item>
/// <item>Double or nothing: three rounds, each starting on 2 to 4 HP, with no wire cutting; dying in any
/// round ends the run. Each of its five loads has 2 to 8 shells, equally likely, max(1, n/2) of them
/// live, and 2 to 5 items.</item>
/// <item>A round that outlasts its fifth load repeats that one. Items stay between loads and are cleared
/// between rounds.</item>
/// </list>
/// </summary>
/// <param name="rng">Draws the health, the shells, the items and the dealer's random choices.</param>
/// <param name="advisor">Picks the player's move from the player's view.</param>
/// <param name="onPlayerPosition">Sees every position where the player is to move (for sampling).</param>
/// <param name="cheat">The player plays with cheat mode on: it sees every shell (see <see cref="GameTable.View"/>).</param>
public sealed class MatchSimulator(Random rng, Func<GameState, Move> advisor, Action<GameState>? onPlayerPosition = null, bool cheat = false)
{
    // Live and blank shells of each load, for the three rounds of a normal match. Written out here, not taken from
    // the advisor (ReloadNormal.Loads), for the same reason GameTable shares no code with it.
    private static readonly (int Live, int Blank)[][] NormalLoads =
    [
        [(1, 2), (3, 2), (3, 2), (3, 3), (5, 2)],
        [(1, 1), (2, 2), (3, 2), (3, 3), (5, 2)],
        [(1, 2), (4, 4), (3, 2), (4, 2), (5, 3)],
    ];

    // Starting health and items a load for the same rounds.
    private static readonly (int Hp, int Items)[] NormalRounds = [(2, 0), (4, 2), (6, 4)];

    // A round's loads are laid out up front; past the last one it repeats.
    private const int Loads = 5;

    // Player moves made so far in the match.
    private int _playerMoves;
    // The items left after the round being played stay for the next run (GameState.ItemsCarryOver).
    private bool _itemsCarryOver;

    /// <summary>The advisor's pick, as the live overlay shows it: the solver's ranking, then the recommender's.</summary>
    public static Move AdvisorPick(GameState view, int budgetMs)
    {
        // Search the position, then take the top move as the overlay would show it.
        var solver = new Solver();
        var moves = solver.Analyze(view, budgetMs);
        return Recommender.Rank(view, moves)[0].Move;
    }

    /// <summary>A baseline player: no items; shoots the dealer when a live is at least as likely as a blank.</summary>
    public static Move NaivePick(GameState view) =>
        new(view.ChanceCurrentLive() >= 0.5 ? MoveKind.ShootOpponent : MoveKind.ShootSelf);

    public MatchResult Play(MatchMode mode)
    {
        // Counters for each of the three rounds.
        _playerMoves = 0;
        var attempts = new int[3];
        var wins = new int[3];
        for (int round = 0; round < 3; round++)
        {
            _itemsCarryOver = mode == MatchMode.DoubleOrNothing && round == 2;
            // Retry a round until it's won (normal mode) or the match is lost.
            while (true)
            {
                attempts[round]++;
                bool won = mode == MatchMode.Normal ? PlayNormalRound(round) : PlayDoubleOrNothingRound();
                if (won) { wins[round]++; break; }
                bool canRetry = mode == MatchMode.Normal && round < 2 && attempts[round] < 1000;
                if (!canRetry) return new MatchResult(false, attempts, wins, _playerMoves);
            }
        }
        return new MatchResult(true, attempts, wins, _playerMoves);
    }

    /// <summary>One round of a normal match (0 to 2). True when the player won.</summary>
    public bool PlayNormalRound(int round)
    {
        var (hp, items) = NormalRounds[round];
        var loads = NormalLoads[round].Select(l => (l.Live, l.Blank, items)).ToArray();
        return PlayRound(new GameTable(rng, hp, doubleOrNothing: false, suddenDeath: round == 2), loads);
    }

    /// <summary>One round of a double or nothing run. True when the player won.</summary>
    public bool PlayDoubleOrNothingRound()
    {
        var table = new GameTable(rng, rng.Next(2, 5), doubleOrNothing: true, suddenDeath: false);
        var loads = new (int, int, int)[Loads];
        for (int i = 0; i < Loads; i++)
        {
            int total = rng.Next(2, 9), live = Math.Max(1, total / 2);
            loads[i] = (live, total - live, rng.Next(2, 6));
        }
        return PlayRound(table, loads);
    }

    private bool PlayRound(GameTable table, (int Live, int Blank, int Items)[] loads)
    {
        for (int load = 0; load < 200; load++)
        {
            var (live, blank, items) = loads[Math.Min(load, Loads - 1)];
            table.NewLoad(load, live, blank, items);
            PlayLoad(table);
            if (table.RoundOver) return table.PlayerWon;
        }
        throw new InvalidOperationException("A round didn't end after 200 loads.");
    }

    private void PlayLoad(GameTable table)
    {
        for (int step = 0; !table.LoadOver; step++)
        {
            if (step > 500) throw new InvalidOperationException("A load didn't end after 500 moves.");
            if (!table.PlayersTurn) { table.PlayDealer(); continue; }
            var view = table.View(cheat);
            view.ItemsCarryOver = _itemsCarryOver;
            onPlayerPosition?.Invoke(view.Clone());
            table.Play(advisor(view));
            _playerMoves++;
        }
    }
}
