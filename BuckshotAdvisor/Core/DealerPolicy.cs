namespace BuckshotAdvisor.Core;

/// <summary>
/// How the game's own dealer plays a normal (not endless) match, for <see cref="DealerModel.Realistic"/>.
///
/// Checked against the game's dealer script. It decides from what IT knows, never the player's looks:
/// <list type="bullet">
/// <item>An unknown shell is a plain coin flip between you and itself, whatever the counts say (the
/// counts only steer it in endless mode). With a handsaw the flip is "saw and shoot you" or "shoot
/// itself".</item>
/// <item>A known live (its magnifier, or the last shell): saw if it can, shoot you. A known blank:
/// invert it if it can, else shoot itself.</item>
/// <item>Items, before the shot: heal when hurt (medicine only without cigarettes, above 1 HP and
/// once per turn, its own or a stolen one),
/// look when it doesn't know, rack with beer unless it knows a live, use a burner phone when more
/// than two shells are left, cuff you whenever more than one shell is left.</item>
/// <item>Holding adrenaline, it treats your items as its own, after its own ones: the same rules
/// pick what it steals, and a handsaw it could steal counts for the coin flip.</item>
/// </list>
/// The real dealer goes through its items in inventory order, which isn't sent; this uses one fixed
/// order. The dealer's moves are returned one at a time (one item use, or a shot); the solver calls
/// this again after each item use.
/// </summary>
public static class DealerPolicy
{
    /// <summary>The items it uses before shooting, in the order this model checks them.</summary>
    private static readonly Item[] UseOrder =
    [
        Item.Cigarettes, Item.ExpiredMedicine, Item.MagnifyingGlass, Item.Beer, Item.Inverter, Item.BurnerPhone,
    ];

    public static List<(double P, Move M)> Choose(GameState s)
    {
        var own = s.DealerItems;
        var yours = s.PlayerItems;
        bool Has(Item i) => own[(int)i] > 0;
        bool CanSteal(Item i) => Has(Item.Adrenaline) && yours[(int)i] > 0;
        Move Steal(Item i) => new(MoveKind.UseItem, Item.Adrenaline, i);
        bool moreThanOne = s.Remaining > 1;

        // It only "knows" a shell it looked at, or the last one; two lives left is still a coin flip.
        bool knows = s.Remaining == 1 || (s.DealerKnowsCurrent && s.Known[0] != ShellKnowledge.Unknown);
        double pLive = DealerChanceLive(s);
        bool knowsLive = knows && pLive == 1, knowsBlank = knows && pLive == 0;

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

        foreach (var item in UseOrder)
            if (Has(item) && Wants(item)) return [(1, new Move(MoveKind.UseItem, item))];

        bool cuff = Has(Item.Handcuffs) && Wants(Item.Handcuffs);
        bool canSaw = Has(Item.Handsaw) && !s.SawActive;

        // Its own items come first; then yours, when it has adrenaline to take them with. Its own
        // cuffs and saw ride along with the shot instead.
        foreach (var item in UseOrder)
            if (CanSteal(item) && Wants(item)) return [(1, Steal(item))];
        if (!cuff && CanSteal(Item.Handcuffs) && Wants(Item.Handcuffs)) return [(1, Steal(Item.Handcuffs))];
        if (!canSaw && CanSteal(Item.Handsaw) && Wants(Item.Handsaw)) return [(1, Steal(Item.Handsaw))];

        // A sawn-off barrel means it chose to shoot you: it only saws for that.
        if (knowsLive || s.SawActive) return [(1, new Move(MoveKind.ShootOpponent, WithSaw: canSaw, WithCuffs: cuff))];
        if (knowsBlank) return [(1, new Move(MoveKind.ShootSelf, WithCuffs: cuff))];

        var shootYou = !canSaw && CanSteal(Item.Handsaw) && !s.SawActive
            ? Steal(Item.Handsaw) // then, with the barrel sawn off, it shoots you
            : new Move(MoveKind.ShootOpponent, WithSaw: canSaw, WithCuffs: cuff);
        return
        [
            (0.5, shootYou),
            (0.5, new Move(MoveKind.ShootSelf, WithCuffs: cuff)),
        ];
    }

    /// <summary>
    /// The dealer's own estimate that the chambered shell is live. It ignores the player's magnifier and
    /// phone reveals; it only knows the counts, its own magnifier look, and any inverter use.
    /// </summary>
    public static double DealerChanceLive(GameState s)
    {
        if (s.Remaining == 0) return 0;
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
