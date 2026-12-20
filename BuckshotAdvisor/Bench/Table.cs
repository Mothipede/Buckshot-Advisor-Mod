using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Bench;

/// <summary>
/// One load being played for real: the hidden shell order, and what each side has seen of it.
///
/// <see cref="Truth"/> is a <see cref="GameState"/> in which every shell is known, so
/// <see cref="Rules.Apply"/> settles every shot, beer and inverter exactly; only expired medicine and
/// the burner phone are left to chance. The player and the dealer each get a view built from it that
/// hides what that side hasn't seen: the player's view is what the advisor reads in a real game, the
/// dealer's is what <see cref="DealerPolicy"/> decides from.
/// </summary>
public sealed class Table
{
    // The real state, with every shell known.
    public GameState Truth { get; private set; }

    // Per shell still in the gun (index 0 is chambered): has this side seen it?
    private bool[] _playerKnows;
    private bool[] _dealerKnows;
    // An inverter was used on the chambered shell while this side didn't know what it was.
    private bool _playerInverted, _dealerInverted;

    // Randomness for the shell order, medicine and phone.
    private readonly Random _rng;

    /// <summary>Starts a load. <paramref name="carry"/> holds the HP, items and match flags; its shells are replaced.</summary>
    public Table(GameState carry, int live, int blank, Random rng)
    {
        _rng = rng;
        // Lay out the lives then the blanks, and shuffle them.
        var shells = new ShellKnowledge[live + blank];
        for (int i = 0; i < shells.Length; i++) shells[i] = i < live ? ShellKnowledge.Live : ShellKnowledge.Blank;
        rng.Shuffle(shells);

        // Start from the carried-over state with the new shells.
        var t = carry.Clone();
        t.Live = live;
        t.Blank = blank;
        t.Known = shells;
        t.CurrentInverted = false;
        // The game's reload: cuffs come off, the barrel grows back, the player moves first.
        t.SawActive = false;
        t.PlayerCuffed = t.DealerCuffed = t.CuffsOn = false;
        t.DealerKnowsCurrent = false;
        t.DealerTookMedicine = false;
        t.Turn = Side.Player;
        Truth = t;
        // Nobody has seen any shell yet.
        _playerKnows = new bool[shells.Length];
        _dealerKnows = new bool[shells.Length];
    }

    // The load ends when the gun is empty or someone is dead.
    public bool LoadOver => Truth.Remaining == 0 || Truth.PlayerHp <= 0 || Truth.DealerHp <= 0;

    /// <summary>What the player can see: the state the advisor gets from the game.</summary>
    public GameState PlayerView() => View(_playerKnows, _playerInverted);

    /// <summary>
    /// What the player sees with cheat mode on: every shell as it really is (the game's shell order),
    /// plus whether the dealer has looked at the chambered one, as the bridge reports them.
    /// </summary>
    public GameState CheatView()
    {
        // Every shell as it really is.
        var v = Truth.Clone();
        v.CurrentInverted = false;
        v.DealerKnowsCurrent = _dealerKnows.Length > 0 && _dealerKnows[0];
        return v;
    }

    /// <summary>What the dealer can see: its own looks only.</summary>
    public GameState DealerView() => View(_dealerKnows, _dealerInverted);

    private GameState View(bool[] knows, bool inverted)
    {
        // Start from the truth and hide the shells this side hasn't seen.
        var v = Truth.Clone();
        for (int i = 0; i < v.Known.Length; i++)
            if (!knows[i]) v.Known[i] = ShellKnowledge.Unknown;
        v.CurrentInverted = false;
        if (inverted && !knows[0])
        {
            // An unknown inverted shell is counted as its ORIGINAL type (see GameState.CurrentInverted).
            v.CurrentInverted = true;
            v.Recount(Truth.Known[0] != ShellKnowledge.Live);
        }
        v.DealerKnowsCurrent = _dealerKnows.Length > 0 && _dealerKnows[0];
        return v;
    }

    /// <summary>
    /// One option drawn at random, weighted by its chance, with a single <see cref="Random.NextDouble"/>;
    /// the last one when rounding leaves the weights a hair short of 1.
    /// </summary>
    public static T Draw<T>(Random rng, IReadOnlyList<(double P, T Option)> options)
    {
        double r = rng.NextDouble(), acc = 0;
        foreach (var (p, option) in options)
        {
            acc += p;
            if (r < acc) return option;
        }
        return options[^1].Option;
    }

    /// <summary>Plays one move by the side whose turn it is.</summary>
    public void Play(Move m)
    {
        var actor = Truth.Turn;
        // The item actually used (the stolen one for adrenaline).
        Item? item = m.Kind == MoveKind.UseItem ? (m.Item == Item.Adrenaline ? m.Stolen : m.Item) : null;
        // The dealer's view before the move, for an inverter on a shell it was sure of.
        bool dealerWasSure = actor == Side.Dealer && item == Item.Inverter && DealerPolicy.KnowsShell(DealerView());

        // Pick one outcome at random, weighted by its chance.
        Truth = Draw(_rng, Rules.Apply(Truth, m)).Clone();
        // The real dealer's look stays with the real shell; Rules only tracks it for the player's model.
        Truth.DealerKnowsCurrent = false;

        if (m.Kind != MoveKind.UseItem || item == Item.Beer)
        {
            // The chambered shell left the gun, and everyone saw what it was.
            _playerKnows = _playerKnows[1..];
            _dealerKnows = _dealerKnows[1..];
            _playerInverted = _dealerInverted = false;
            return;
        }

        // An item that didn't remove the shell: update who knows what.
        switch (item)
        {
            case Item.MagnifyingGlass:
                (actor == Side.Player ? _playerKnows : _dealerKnows)[0] = true;
                break;
            case Item.BurnerPhone when actor == Side.Player && Truth.Remaining > 1:
                // "Shell number N is ...": a random shell other than the chambered one.
                _playerKnows[_rng.Next(1, Truth.Remaining)] = true;
                break;
            case Item.Inverter:
                if (dealerWasSure)
                {
                    // The dealer knew the shell, so it knows it after the swap; its shot comes next and
                    // shows the player what it was before the player moves again (as Rules assumes).
                    _dealerKnows[0] = _playerKnows[0] = true;
                    _dealerInverted = _playerInverted = false;
                    break;
                }
                if (!_playerKnows[0]) _playerInverted = !_playerInverted;
                if (!_dealerKnows[0]) _dealerInverted = !_dealerInverted;
                break;
        }
    }
}
