namespace BuckshotAdvisor.Core;

/// <summary>
/// How the game's own dealer plays, for <see cref="DealerModel.Realistic"/>.
///
/// Checked against the game's dealer script. It decides from what IT knows, never the player's looks:
/// <list type="bullet">
/// <item>An unknown shell is a plain coin flip between you and itself, whatever the counts say. In
/// double or nothing (<see cref="GameState.DoubleOrNothing"/>) the counts decide instead: more lives
/// left, it shoots you; more blanks, itself; a tie, the coin. There it also knows a shell the counts
/// settle. With a handsaw the choice is "saw and shoot you" or "shoot itself".</item>
/// <item>A known live (its magnifier, or the last shell): saw if it can, shoot you. A known blank:
/// invert it if it can, else shoot itself.</item>
/// <item>Items, before the shot: heal when hurt (medicine only without cigarettes, above 1 HP and
/// once per turn, its own or a stolen one),
/// look when it doesn't know, rack with beer unless it knows a live, use a burner phone when more
/// than two shells are left, cuff you whenever more than one shell is left.</item>
/// <item>Holding adrenaline, it treats your items as its own, after its own ones: the same rules
/// pick what it steals, and a handsaw it could steal counts for the coin flip.</item>
/// </list>
/// The real dealer goes through its items in tray order. With <see cref="GameState.RealDealer"/> that
/// order is known and followed (<see cref="ChooseByTray"/>). The old brain and an older bridge go without
/// it, and then one fixed order is used. The dealer's moves are returned one at a time (one item use, or a shot); the solver calls
/// this again after each item use.
/// </summary>
public static class DealerPolicy
{
    /// <summary>The items it uses before shooting, in the order they are checked when the trays' order isn't known.</summary>
    private static readonly Item[] UseOrder =
    [
        Item.Cigarettes, Item.ExpiredMedicine, Item.MagnifyingGlass, Item.Beer, Item.Inverter, Item.BurnerPhone,
    ];

    /// <summary>
    /// His next move with <see cref="GameState.RealDealer"/>, step by step as the game's own script does it:
    /// he goes through his tray in the order the items were dealt, then (holding adrenaline) through the
    /// player's, and uses the first item he wants. When none is left he decides who to shoot.
    /// </summary>
    private static (double P, Move M, Move Other) ChooseByTray(GameState s)
    {
        bool knows = KnowsShell(s);
        double pLive = DealerChanceLive(s);
        bool knowsLive = knows && pLive == 1, knowsBlank = knows && pLive == 0;
        // Normal mode: he still goes by the blank he just racked.
        if (!knows && s.DealerAimSelf && !s.DoubleOrNothing) knows = knowsBlank = true;

        bool moreThanOne = s.Remaining > 1, canSteal = s.DealerItems[(int)Item.Adrenaline] > 0;
        bool cigarettes = s.DealerItems[(int)Item.Cigarettes] > 0 || s.DealerSawCigs;
        bool Wants(Item i) => i switch
        {
            Item.MagnifyingGlass => !knows && moreThanOne,
            Item.Cigarettes => s.DealerHp < s.MaxHp,
            Item.ExpiredMedicine => s.DealerHp > 1 && s.DealerHp < s.MaxHp && !cigarettes && !s.DealerTookMedicine,
            Item.Beer => !knowsLive && moreThanOne,
            Item.Handcuffs => !s.PlayerCuffed && !s.CuffsOn && moreThanOne,
            Item.Handsaw => !s.SawActive && knowsLive,
            Item.BurnerPhone => s.Remaining > 2,
            Item.Inverter => knowsBlank,
            _ => false,
        };

        for (uint tray = s.DealerOrder; tray != 0; tray >>= 4)
            if (Wants(First(tray))) return (1, new Move(MoveKind.UseItem, First(tray)), default);
        if (canSteal)
            for (uint tray = s.PlayerOrder; tray != 0; tray >>= 4)
                if (Wants(First(tray))) return (1, new Move(MoveKind.UseItem, Item.Adrenaline, First(tray)), default);

        // A sawn-off barrel means he chose to shoot the player: he only saws for that.
        if (knowsLive || s.SawActive) return (1, new Move(MoveKind.ShootOpponent), default);
        if (knowsBlank) return (1, new Move(MoveKind.ShootSelf), default);

        bool ownSaw = s.DealerItems[(int)Item.Handsaw] > 0, saw = ownSaw || (canSteal && s.PlayerItems[(int)Item.Handsaw] > 0);
        // Double or nothing: he still aims at himself after racking a blank, unless a saw makes him choose again.
        if (s.DealerAimSelf && !saw) return (1, new Move(MoveKind.ShootSelf), default);

        // Unknown shell: a coin flip (or the count rule in double or nothing), and he saws first if he can.
        var shootSelf = new Move(MoveKind.ShootSelf);
        var shootYou = !saw ? new Move(MoveKind.ShootOpponent)
            : ownSaw ? new Move(MoveKind.UseItem, Item.Handsaw)
            : new Move(MoveKind.UseItem, Item.Adrenaline, Item.Handsaw);
        double pYou = ChanceItShootsYou(s);
        if (pYou >= 1) return (1, shootYou, default);
        if (pYou <= 0) return (1, shootSelf, default);
        return (pYou, shootYou, shootSelf);

        static Item First(uint tray) => (Item)((tray & 15) - 1);
    }

    /// <summary>The dealer's next move, with a chance for each when it's a coin flip.</summary>
    public static List<(double P, Move M)> Choose(GameState s)
    {
        var (p, move, other) = Next(s);
        return p < 1 ? [(p, move), (1 - p, other)] : [(1, move)];
    }

    /// <summary>The same without a list: he plays M with chance P, Other the rest of the time.</summary>
    internal static (double P, Move M, Move Other) Next(GameState s)
    {
        if (s.RealDealer) return ChooseByTray(s);
        // own = the dealer's tray, yours = the player's tray.
        var own = s.DealerItems;
        var yours = s.PlayerItems;
        // Small helpers: does it hold the item, could it steal it, and the steal move itself.
        bool Has(Item i) => own[(int)i] > 0;
        bool CanSteal(Item i) => Has(Item.Adrenaline) && yours[(int)i] > 0;
        Move Steal(Item i) => new(MoveKind.UseItem, Item.Adrenaline, i);
        bool moreThanOne = s.Remaining > 1;

        // What the dealer itself knows about the chambered shell.
        bool knows = KnowsShell(s);
        double pLive = DealerChanceLive(s);
        bool knowsLive = knows && pLive == 1, knowsBlank = knows && pLive == 0;

        // Whether the dealer would want to use this item right now (its own rules).
        bool Wants(Item i) => i switch
        {
            Item.Cigarettes => s.DealerHp < s.MaxHp,
            Item.ExpiredMedicine => !Has(Item.Cigarettes) && s.DealerHp > 1 && s.DealerHp < s.MaxHp && !s.DealerTookMedicine,
            Item.MagnifyingGlass => !knows && moreThanOne,
            Item.Beer => !knowsLive && moreThanOne,
            Item.Inverter => knowsBlank,
            Item.BurnerPhone => s.Remaining > 2,
            Item.Handcuffs => !s.PlayerCuffed && !s.CuffsOn && moreThanOne,
            Item.Handsaw => !s.SawActive && knowsLive,
            _ => false,
        };

        // Use the first item it wants, one per call.
        foreach (var item in UseOrder)
            if (Has(item) && Wants(item)) return (1, new Move(MoveKind.UseItem, item), default);

        // Cuffs and saw are decided here but ride along with the shot.
        bool cuff = Has(Item.Handcuffs) && Wants(Item.Handcuffs);
        bool canSaw = Has(Item.Handsaw) && !s.SawActive;

        // Its own items come first; then yours, when it has adrenaline to take them with. Its own
        // cuffs and saw ride along with the shot instead.
        foreach (var item in UseOrder)
            if (CanSteal(item) && Wants(item)) return (1, Steal(item), default);
        if (!cuff && CanSteal(Item.Handcuffs) && Wants(Item.Handcuffs)) return (1, Steal(Item.Handcuffs), default);
        if (!canSaw && CanSteal(Item.Handsaw) && Wants(Item.Handsaw)) return (1, Steal(Item.Handsaw), default);

        // A sawn-off barrel means it chose to shoot you: it only saws for that.
        if (knowsLive || s.SawActive) return (1, new Move(MoveKind.ShootOpponent, WithSaw: canSaw, WithCuffs: cuff), default);
        if (knowsBlank) return (1, new Move(MoveKind.ShootSelf, WithCuffs: cuff), default);

        var shootYou = !canSaw && CanSteal(Item.Handsaw) && !s.SawActive
            ? Steal(Item.Handsaw) // then, with the barrel sawn off, it shoots you
            : new Move(MoveKind.ShootOpponent, WithSaw: canSaw, WithCuffs: cuff);
        var shootSelf = new Move(MoveKind.ShootSelf, WithCuffs: cuff);
        // Unknown shell: coin flip (or the count rule in double or nothing).
        double pYou = ChanceItShootsYou(s);
        if (pYou >= 1) return (1, shootYou, default);
        if (pYou <= 0) return (1, shootSelf, default);
        return (pYou, shootYou, shootSelf);
    }

    /// <summary>
    /// Whether the dealer is sure what the chambered shell is. It only "knows" a shell it looked at (its
    /// magnifier, or one it inverted after knowing it), or the last one; two lives left is still a coin
    /// flip. In double or nothing it also knows when the counts settle it (FigureOutShell), and an
    /// inverter on such a shell doesn't make it unsure: all lives left means it now fires blank.
    /// </summary>
    public static bool KnowsShell(GameState s)
    {
        // Empty gun: nothing to know. Last shell: the counts give it away.
        if (s.Remaining == 0) return false;
        if (s.Remaining == 1) return true;
        // It looked with its own magnifier this turn.
        if (s.DealerKnowsCurrent && s.Known[0] != ShellKnowledge.Unknown) return true;
        return s.DoubleOrNothing && (s.Live == 0 || s.Blank == 0);
    }

    /// <summary>
    /// The game's CoinFlip on a shell the dealer doesn't know. Normally a fair coin. In double or
    /// nothing it shoots you when more lives than blanks are left, itself when fewer, and only flips
    /// on a tie. It counts real shell types: when an unknown shell was inverted, those counts depend
    /// on what the shell was, and if the two cases disagree it is taken as a coin flip.
    /// </summary>
    private static double ChanceItShootsYou(GameState s)
    {
        // Normal mode: always a fair coin.
        if (!s.DoubleOrNothing) return 0.5;
        // Count rule: more lives -> shoot you, more blanks -> shoot itself, tie -> coin.
        static double Rule(int live, int blank) => live > blank ? 1 : live < blank ? 0 : 0.5;
        if (!s.CurrentInverted || s.Known[0] != ShellKnowledge.Unknown) return Rule(s.Live, s.Blank);
        // Counts hold the original type; the inverter turned one live into a blank or one blank into a live.
        double asLive = s.Live > 0 ? Rule(s.Live - 1, s.Blank + 1) : -1;
        double asBlank = s.Blank > 0 ? Rule(s.Live + 1, s.Blank - 1) : -1;
        if (asLive < 0) return asBlank;
        if (asBlank < 0 || asLive == asBlank) return asLive;
        return 0.5;
    }

    /// <summary>
    /// The dealer's own estimate that the chambered shell is live. It ignores the player's magnifier and
    /// phone reveals; it only knows the counts, its own magnifier look, and any inverter use.
    /// </summary>
    public static double DealerChanceLive(GameState s)
    {
        // Empty gun: no chance of live.
        if (s.Remaining == 0) return 0;
        // It looked: certain.
        if (s.DealerKnowsCurrent && s.Known[0] != ShellKnowledge.Unknown)
            return s.Known[0] == ShellKnowledge.Live ? 1 : 0;

        // Live/Blank count real types, except an unknown inverted shell still counts as its original type.
        // A shell the player knows has already been folded into the real counts, which is fine: the counts
        // are public. Only the per-position knowledge is private to the player.
        double p = (double)s.Live / s.Remaining;
        if (s.Known[0] != ShellKnowledge.Unknown) return p;
        return s.CurrentInverted ? 1 - p : p;
    }
}
