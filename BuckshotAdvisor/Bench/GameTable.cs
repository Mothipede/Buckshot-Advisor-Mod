using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Bench;

/// <summary>
/// One round of the game played for real: health, both trays in order, the hidden shells and the dealer.
///
/// It follows the game's scripts (v2.2.0.6) and shares no rules code with the advisor
/// (<see cref="Rules"/>, <see cref="DealerPolicy"/>), so a mistake in the advisor's picture of the game
/// costs it wins here, like it would in the game. The player sees the table through <see cref="View"/>.
/// </summary>
public sealed class GameTable
{
    private const int MaxSlots = 8;
    private static readonly int Kinds = Enum.GetValues<Item>().Length;

    // The most of each item a side can get in a round, in the order of Item (0: not in this mode).
    private static readonly int[] NormalLimits = [8, 2, 8, 8, 8, 0, 0, 0, 0];
    private static readonly int[] DoubleOrNothingLimits = [3, 1, 2, 3, 1, 1, 8, 2, 1];

    private readonly Random _rng;
    private readonly bool _doubleOrNothing, _suddenDeath;
    private readonly int _maxHp;
    private readonly int[] _limits;
    private int _playerHp, _dealerHp;
    private bool _playerCut, _dealerCut; // the defibrillator wire is cut: no more healing

    private readonly List<Item> _playerTray = [], _dealerTray = [];
    private readonly int[] _playerCounts, _dealerCounts; // the game's own item counts, which its limits go by
    private List<Item> _dealerListed = []; // the items the dealer last listed: he looks for cigarettes in this list
    private int _box, _load;

    // The shells left, chambered one first (true: live), and who has seen or heard which.
    private readonly List<bool> _shells = [], _playerKnows = [], _dealerHeard = [];
    private bool _playerFlipped; // the player inverted a chambered shell they hadn't seen
    private int _dealerCall;     // the last call told him about one of the next this many shells
    private int _dealerEarlierCall; // the same for the call before it
    private bool _sawed;
    private Side _turn;

    // Cuffed: the cuffs are on. Skipped: they have cost their turn, and come off after the next one.
    private bool _playerCuffed, _playerSkipped, _dealerCuffed, _dealerSkipped;

    // What the dealer means to do. After a beer in double or nothing the aim stays, though the shell is gone.
    private Side? _aim;
    private bool? _dealerShell; // what he takes the chambered shell for
    private bool _dealerSure;

    public GameTable(Random rng, int hp, bool doubleOrNothing, bool suddenDeath)
    {
        _rng = rng;
        _playerHp = _dealerHp = _maxHp = hp;
        _doubleOrNothing = doubleOrNothing;
        _suddenDeath = suddenDeath;
        _limits = doubleOrNothing ? DoubleOrNothingLimits : NormalLimits;
        _playerCounts = new int[Kinds];
        _dealerCounts = new int[Kinds];
    }

    public bool PlayersTurn => _turn == Side.Player;
    public bool RoundOver => _playerHp <= 0 || _dealerHp <= 0;
    public bool PlayerWon => _dealerHp <= 0;
    public bool LoadOver => RoundOver || _shells.Count == 0;

    // ----- a new load -----

    /// <summary>Deals each side a box of items and loads the gun. The player moves first.</summary>
    public void NewLoad(int load, int live, int blank, int items)
    {
        _load = load;
        if (items > 0) Deal(items);

        var shells = new bool[live + blank];
        Array.Fill(shells, true, 0, live);
        _rng.Shuffle(shells);
        _shells.Clear();
        _shells.AddRange(shells);
        _playerKnows.Clear();
        _playerKnows.AddRange(new bool[shells.Length]);
        _dealerHeard.Clear();
        _dealerHeard.AddRange(new bool[shells.Length]);
        _playerFlipped = false;
        _dealerCall = _dealerEarlierCall = 0;
        _playerCuffed = _playerSkipped = _dealerCuffed = _dealerSkipped = false;
        _turn = Side.Player;
        // A sawn barrel stays sawn: it only grows back after a shot.
    }

    private void Deal(int items)
    {
        _box = items;
        bool noSaw = _load == 0 && _maxHp == 2;
        for (int i = 0; i < items && _playerTray.Count < MaxSlots; i++) _playerTray.Add(Draw(_playerCounts, noSaw));
        for (int i = 0; i < items && _dealerTray.Count < MaxSlots; i++)
        {
            var item = Draw(_dealerCounts, noSaw);
            _dealerTray.Add(item);
            _dealerListed.Add(item);
        }
    }

    // One item, each kind below its limit equally likely.
    private Item Draw(int[] counts, bool noSaw)
    {
        var open = new List<Item>();
        for (int i = 0; i < Kinds; i++)
            if (_limits[i] != 0 && counts[i] != _limits[i] && !(noSaw && i == (int)Item.Handsaw)) open.Add((Item)i);
        var item = open[_rng.Next(open.Count)];
        counts[(int)item]++;
        return item;
    }

    // ----- what the player sees -----

    /// <summary>The position as the bridge reports it to the advisor. With <paramref name="cheat"/> every shell is known.</summary>
    public GameState View(bool cheat = false)
    {
        var known = new ShellKnowledge[_shells.Count];
        for (int i = 0; i < known.Length; i++)
            if (cheat || _playerKnows[i]) known[i] = _shells[i] ? ShellKnowledge.Live : ShellKnowledge.Blank;
        var view = new GameState
        {
            Live = _shells.Count(live => live), Blank = _shells.Count(live => !live), Known = known,
            PlayerHp = _playerHp, DealerHp = _dealerHp, MaxHp = _maxHp, Turn = _turn, SawActive = _sawed,
            PlayerCuffed = _playerCuffed && !_playerSkipped, DealerCuffed = _dealerCuffed && !_dealerSkipped,
            CuffsOn = (_playerCuffed && _playerSkipped) || (_dealerCuffed && _dealerSkipped),
            DoubleOrNothing = _doubleOrNothing, SuddenDeath = _suddenDeath, ItemsPerBox = _box, LoadIndex = _load,
            DealerCall = _dealerCall, DealerEarlierCall = _dealerEarlierCall, DealerSawCigs = _dealerListed.Contains(Item.Cigarettes),
        };
        foreach (var item in _playerTray) view.PlayerItems[(int)item]++;
        foreach (var item in _dealerTray) view.DealerItems[(int)item]++;
        view.LayTrays(_playerTray, _dealerTray);
        if (!cheat && _playerFlipped && _shells.Count > 0 && !_playerKnows[0])
        {
            // An unknown inverted shell is counted as its original type (see GameState.CurrentInverted).
            view.CurrentInverted = true;
            view.Recount(!_shells[0]);
        }
        return view;
    }

    // ----- health and shells -----

    private void Hurt(Side side, int damage)
    {
        if (side == Side.Player) _playerHp = Math.Max(0, _playerHp - damage);
        else _dealerHp = Math.Max(0, _dealerHp - damage);
        CutWires();
    }

    private void Heal(Side side, int health)
    {
        if (side == Side.Player && !_playerCut) _playerHp = Math.Min(_maxHp, _playerHp + health);
        if (side == Side.Dealer && !_dealerCut) _dealerHp = Math.Min(_maxHp, _dealerHp + health);
        CutWires();
    }

    // The last normal round: at 2 health or less the wire is cut, which leaves 1.
    private void CutWires()
    {
        if (!_suddenDeath) return;
        if (_playerHp is > 0 and <= 2 && !_playerCut) { _playerCut = true; _playerHp = 1; }
        if (_dealerHp is > 0 and <= 2 && !_dealerCut) { _dealerCut = true; _dealerHp = 1; }
    }

    private void EjectShell()
    {
        _shells.RemoveAt(0);
        _playerKnows.RemoveAt(0);
        _dealerHeard.RemoveAt(0);
        _playerFlipped = false;
    }

    // ----- the player -----

    /// <summary>Plays the player's move, with anything used along with the shot.</summary>
    public void Play(Move move)
    {
        if (move.WithSmoke) UseOwn(Item.Cigarettes);
        if (move.WithCuffs) UseOwn(Item.Handcuffs);
        if (move.WithSaw) UseOwn(Item.Handsaw);
        if (move.Kind == MoveKind.UseItem)
        {
            if (move.Item != Item.Adrenaline) { UseOwn(move.Item!.Value); return; }
            var stolen = move.Stolen!.Value;
            Take(_playerTray, Item.Adrenaline);
            _playerCounts[(int)Item.Adrenaline]--;
            Take(_dealerTray, stolen);
            _dealerListed.Remove(stolen);
            _dealerCounts[(int)stolen]--;
            // The game lowers the player's own count for a stolen item too.
            _playerCounts[(int)stolen]--;
            Use(stolen);
            return;
        }

        bool live = _shells[0], atSelf = move.Kind == MoveKind.ShootSelf;
        if (live) Hurt(atSelf ? Side.Player : Side.Dealer, _sawed ? 2 : 1);
        EjectShell();
        _sawed = false;
        // A blank at yourself: another turn.
        if (LoadOver || (!live && atSelf)) return;
        if (_dealerCuffed && !_dealerSkipped) { _dealerSkipped = true; return; }
        _dealerCuffed = false;
        _turn = Side.Dealer;
    }

    private static void Take(List<Item> tray, Item item)
    {
        if (!tray.Remove(item)) throw new InvalidOperationException($"There is no {item} to use.");
    }

    private void UseOwn(Item item)
    {
        Take(_playerTray, item);
        _playerCounts[(int)item]--;
        Use(item);
    }

    private void Use(Item item)
    {
        switch (item)
        {
            case Item.MagnifyingGlass: _playerKnows[0] = true; break;
            case Item.Cigarettes: Heal(Side.Player, 1); break;
            case Item.Beer: EjectShell(); break;
            case Item.Handsaw:
                if (_sawed) throw new InvalidOperationException("The barrel is already sawn off.");
                _sawed = true;
                break;
            case Item.Handcuffs:
                if (_dealerCuffed) throw new InvalidOperationException("The dealer is already cuffed.");
                _dealerCuffed = true;
                _dealerSkipped = false;
                break;
            case Item.Inverter:
                _shells[0] = !_shells[0];
                if (!_playerKnows[0]) _playerFlipped = !_playerFlipped;
                break;
            case Item.ExpiredMedicine:
                if (_rng.NextDouble() < 0.5) Heal(Side.Player, 2); else Hurt(Side.Player, 1);
                break;
            case Item.BurnerPhone when _shells.Count > 1:
                int named = _rng.Next(1, _shells.Count);
                // The game has no line for the eighth shell: it names the seventh.
                _playerKnows[Math.Min(named, 6)] = true;
                break;
        }
    }

    // ----- the dealer -----

    /// <summary>The dealer's turn and any that follow it, until the player is to move or the load is over.</summary>
    public void PlayDealer()
    {
        while (true)
        {
            bool goesAgain = DealerTurn();
            if (LoadOver) return;
            if (goesAgain) continue;
            if (!_playerCuffed || _playerSkipped) break;
            _playerSkipped = true;
        }
        _playerCuffed = _playerSkipped = false;
        _turn = Side.Player;
    }

    // Items first, then a shot. True when he shot himself with a blank and goes again.
    private bool DealerTurn()
    {
        bool usedSaw = false, usedMedicine = false;
        while (true)
        {
            if (_doubleOrNothing && !_dealerSure && KnowsFromCalls()) SeeShell();
            if (_shells.Count == 1) SeeShell();
            bool countsCigarettes = _dealerListed.Contains(Item.Cigarettes);
            // His own items in the order of the tray, and the player's behind them if he has adrenaline.
            var items = new List<Item>(_dealerTray);
            if (_dealerTray.Contains(Item.Adrenaline)) items.AddRange(_playerTray);

            Item? use = null;
            foreach (var item in items)
            {
                if (!DealerWants(item, countsCigarettes, ref usedSaw, ref usedMedicine)) continue;
                use = item;
                break;
            }
            // Nothing else to use: a saw on a shell he isn't sure of is a guess.
            if (use == null && !usedSaw && !_sawed && items.Contains(Item.Handsaw) && _dealerShell != false)
            {
                _aim = GuessLive() ? Side.Player : Side.Dealer;
                if (_aim == Side.Player)
                {
                    use = Item.Handsaw;
                    usedSaw = _sawed = true;
                }
            }

            _dealerListed = items;
            if (use == null) return DealerShot();
            DealerUse(use.Value);
        }
    }

    private void SeeShell()
    {
        _dealerSure = true;
        _dealerShell = _shells[0];
        _aim = _shells[0] ? Side.Player : Side.Dealer;
    }

    // Whether he uses an item now, with what it does to the gun, the cuffs and his plan.
    private bool DealerWants(Item item, bool countsCigarettes, ref bool usedSaw, ref bool usedMedicine)
    {
        switch (item)
        {
            case Item.MagnifyingGlass when !_dealerSure && _shells.Count != 1:
                SeeShell();
                return true;
            case Item.Cigarettes:
                return _dealerHp < _maxHp;
            case Item.ExpiredMedicine when _dealerHp < _maxHp && _dealerHp != 1 && !countsCigarettes && !usedMedicine:
                usedMedicine = true;
                return true;
            case Item.Beer when _dealerShell != true && _shells.Count != 1:
                // In the normal mode he goes on as if the next shell were the one he knew.
                if (_doubleOrNothing) { _dealerSure = false; _dealerShell = null; }
                return true;
            case Item.Handcuffs when !_playerCuffed && _shells.Count != 1:
                _playerCuffed = true;
                _playerSkipped = false;
                return true;
            case Item.Handsaw when !_sawed && _dealerShell == true:
                usedSaw = _sawed = true;
                return true;
            case Item.BurnerPhone when _shells.Count > 2:
                _dealerHeard[_rng.Next(1, _shells.Count)] = true;
                (_dealerEarlierCall, _dealerCall) = (_dealerCall, _shells.Count - 1);
                return true;
            case Item.Inverter when _dealerSure && _dealerShell == false:
                _shells[0] = _playerKnows[0] = true;
                _playerFlipped = false;
                _dealerShell = true;
                _aim = Side.Player;
                return true;
            default:
                return false;
        }
    }

    private void DealerUse(Item item)
    {
        _dealerCounts[(int)item]--;
        if (!_dealerTray.Remove(item))
        {
            _dealerTray.Remove(Item.Adrenaline);
            _playerTray.Remove(item);
            // The game only gives a stolen handsaw back to the player's limit.
            if (item == Item.Handsaw) _playerCounts[(int)item]--;
        }
        _dealerListed.Remove(item);
        if (item == Item.Beer) EjectShell();
        if (item == Item.Cigarettes) Heal(Side.Dealer, 1);
        if (item == Item.ExpiredMedicine)
        {
            if (_rng.NextDouble() < 0.5) Heal(Side.Dealer, 2);
            else if (!_dealerCut) Hurt(Side.Dealer, 1);
        }
    }

    private bool DealerShot()
    {
        bool atPlayer = _aim == null ? GuessLive() : _aim == Side.Player;
        _aim = null;
        _dealerShell = null;
        _dealerSure = false;
        bool live = _shells[0];
        if (live) Hurt(atPlayer ? Side.Player : Side.Dealer, _sawed ? 2 : 1);
        EjectShell();
        _sawed = false;
        return !live && !atPlayer;
    }

    // Whether his calls and the shells left settle the chambered one.
    private bool KnowsFromCalls()
    {
        if (_dealerHeard[0]) return true;
        int live = _shells.Count(l => l), blank = _shells.Count - live;
        if (live == 0 || blank == 0) return true;
        for (int i = 0; i < _shells.Count; i++)
            if (_dealerHeard[i]) { if (_shells[i]) live--; else blank--; }
        return live == 0 || blank == 0;
    }

    // A coin flip in the normal mode; double or nothing counts the shells first.
    private bool GuessLive()
    {
        int live = _shells.Count(l => l), blank = _shells.Count - live;
        return !_doubleOrNothing || live == blank ? _rng.Next(2) == 1 : live > blank;
    }
}
