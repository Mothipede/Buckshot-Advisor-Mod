using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Bench;

public enum MatchMode { Normal, DoubleOrNothing }

/// <summary>How one simulated match went.</summary>
public sealed record MatchResult(bool Won, int[] RoundAttempts, int[] RoundWins, int PlayerMoves);

/// <summary>
/// Plays whole matches: the player always takes the advisor's first pick, the dealer plays
/// <see cref="DealerPolicy"/> (the solver's copy of the game's dealer AI) from what it can see.
///
/// Match set-up follows the game's RoundManager and ItemManager:
/// <list type="bullet">
/// <item>Every load: 2 to 8 shells, equally likely, max(1, n/2) of them live, in a random order.</item>
/// <item>Items: each side draws its count per load at random from the item kinds, into 8 slots (a draw
/// with the tray full is lost). No handsaw in the first load of a round that starts on 2 HP. Items stay
/// between loads of a round and are cleared between rounds.</item>
/// <item>Normal match: round 1 at 2 HP with no items, round 2 at 4 HP with 2 items a load, round 3 at
/// 5 HP with 4 items a load and the defibrillator wire cut at 2 HP or less. Losing round 1 or 2 just
/// replays it (the defibrillator brings the player back), so the match is decided in round 3.</item>
/// <item>Double or nothing: three rounds, each starting on 2 to 4 HP, 2 to 5 items a load, no wire
/// cutting; dying in any round ends the run.</item>
/// </list>
/// Not modelled, because the game's data for them isn't in its scripts: the campaign's own fixed shell
/// counts per load (the random rule above is used for every load) and any per-item limits on draws.
/// </summary>
public sealed class MatchSimulator
{
    // Tray size on each side, and every item kind.
    private const int MaxSlots = 8;
    private static readonly Item[] Kinds = Enum.GetValues<Item>();

    // Random numbers, how the player picks moves, and the optional sampling hook.
    private readonly Random _rng;
    private readonly Func<GameState, Move> _advisor;
    private readonly Action<GameState>? _onPlayerPosition;
    private readonly bool _cheat;
    private int _playerMoves;

    /// <param name="rng">Draws the health, the shells, the items and the dealer's random choices.</param>
    /// <param name="advisor">Picks the player's move from the player's view.</param>
    /// <param name="onPlayerPosition">Sees every position where the player is to move (for sampling).</param>
    /// <param name="cheat">The player plays with cheat mode on: it sees every shell (see <see cref="Table.CheatView"/>).</param>
    public MatchSimulator(Random rng, Func<GameState, Move> advisor, Action<GameState>? onPlayerPosition = null, bool cheat = false)
    {
        _cheat = cheat;
        _rng = rng;
        _advisor = advisor;
        _onPlayerPosition = onPlayerPosition;
    }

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

    private bool PlayNormalRound(int round)
    {
        // (start HP, items per load) for rounds 1, 2 and 3.
        var (hp, items) = round switch { 0 => (2, 0), 1 => (4, 2), _ => (5, 4) };
        return PlayRound(hp, () => items, doubleOrNothing: false, suddenDeath: round == 2);
    }

    private bool PlayDoubleOrNothingRound() =>
        PlayRound(_rng.Next(2, 5), () => _rng.Next(2, 6), doubleOrNothing: true, suddenDeath: false);

    /// <summary>Plays loads until one side is out of health. True when the player won.</summary>
    private bool PlayRound(int hp, Func<int> itemsPerLoad, bool doubleOrNothing, bool suddenDeath)
    {
        // Fresh health and empty trays for the round.
        var carry = new GameState
        {
            PlayerHp = hp, DealerHp = hp, MaxHp = hp,
            DoubleOrNothing = doubleOrNothing, SuddenDeath = suddenDeath,
        };
        for (int load = 0; load < 200; load++)
        {
            // Deal each side its items for this load.
            int count = itemsPerLoad();
            bool noSaw = load == 0 && hp == 2;
            Deal(carry.PlayerItems, count, noSaw);
            Deal(carry.DealerItems, count, noSaw);
            // What the bridge reports: this load's box, which the advisor takes as the next one's too.
            carry.ItemsPerBox = count;

            // Load 2 to 8 shells, half of them live (at least one).
            int total = _rng.Next(2, 9);
            int live = Math.Max(1, total / 2);
            var table = new Table(carry, live, total - live, _rng);
            PlayLoad(table);
            // Someone died: the round is over.
            carry = table.Truth;
            if (carry.DealerHp <= 0) return true;
            if (carry.PlayerHp <= 0) return false;
        }
        throw new InvalidOperationException("A round didn't end after 200 loads.");
    }

    private void Deal(int[] tray, int count, bool noSaw)
    {
        // Draw random items until the count is reached or the tray is full.
        for (int i = 0; i < count && tray.Sum() < MaxSlots; i++)
        {
            Item item;
            do item = Kinds[_rng.Next(Kinds.Length)];
            while (noSaw && item == Item.Handsaw);
            tray[(int)item]++;
        }
    }

    private void PlayLoad(Table table)
    {
        for (int step = 0; !table.LoadOver; step++)
        {
            if (step > 500) throw new InvalidOperationException("A load didn't end after 500 moves.");
            Move move;
            // Player's turn: the advisor picks from what the player sees.
            if (table.Truth.Turn == Side.Player)
            {
                var view = _cheat ? table.CheatView() : table.PlayerView();
                _onPlayerPosition?.Invoke(view.Clone());
                move = _advisor(view);
                _playerMoves++;
            }
            else
            {
                // Dealer's turn: draw one of its policy's moves by chance.
                var choices = DealerPolicy.Choose(table.DealerView());
                move = choices[^1].M;
                double r = _rng.NextDouble(), acc = 0;
                foreach (var (p, m) in choices)
                {
                    acc += p;
                    if (r < acc) { move = m; break; }
                }
            }
            table.Play(move);
        }
    }
}
