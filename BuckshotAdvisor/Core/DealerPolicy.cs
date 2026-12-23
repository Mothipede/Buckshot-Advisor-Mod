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
/// once per turn, its own or a stolen one), look when it doesn't know, rack with beer unless it knows
/// a live, use a burner phone when more than two shells are left, cuff you whenever more than one shell
/// is left.</item>
/// <item>Holding adrenaline, it treats your items as its own, after its own ones: the same rules
/// pick what it steals, and a handsaw it could steal counts for the coin flip.</item>
/// </list>
/// The dealer goes through its items in tray order (<see cref="GameState.DealerOrder"/>). Its moves are
/// returned one at a time (one item use, or a shot); the solver calls this again after each item use.
/// </summary>
public static class DealerPolicy
{
    /// <summary>The dealer's next move, with a chance for each when it's a coin flip.</summary>
    public static List<(double P, Move M)> Choose(GameState s)
    {
        var (p, move, other) = Next(s);
        return p < 1 ? [(p, move), (1 - p, other)] : [(1, move)];
    }

    /// <summary>
    /// The same without a list: he plays M with chance P, Other the rest of the time. Step by step as the
    /// game's own script does it:
    /// he goes through his tray in the order the items were dealt, then (holding adrenaline) through the
    /// player's, and uses the first item he wants. When none is left he decides who to shoot.
    /// </summary>
    internal static (double P, Move M, Move Other) Next(GameState s)
    {
        bool knows = KnowsShell(s);
        double pLive = DealerChanceLive(s);
        bool knowsLive = knows && pLive == 1, knowsBlank = knows && pLive == 0;
        // Normal mode: he still goes by the blank he just racked.
        if (!knows && s.DealerAimSelf && !s.DoubleOrNothing) knows = knowsBlank = true;

        bool canSteal = s.DealerItems[(int)Item.Adrenaline] > 0;
        bool cigarettes = s.DealerItems[(int)Item.Cigarettes] > 0 || s.DealerSawCigs;
        bool Wants(Item i) => WantsToUse(i, s, knows, knowsLive, knowsBlank, cigarettes);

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

    /// <summary>
    /// Whether the dealer would use this item right now, by what he knows about the chambered shell. With
    /// <paramref name="cigarettes"/> to smoke he leaves the medicine alone.
    /// </summary>
    private static bool WantsToUse(Item item, GameState s, bool knows, bool knowsLive, bool knowsBlank, bool cigarettes) => item switch
    {
        Item.MagnifyingGlass => !knows && s.Remaining > 1,
        Item.Cigarettes => s.DealerHp < s.MaxHp,
        Item.ExpiredMedicine => s.DealerHp > 1 && s.DealerHp < s.MaxHp && !cigarettes && !s.DealerTookMedicine,
        Item.Beer => !knowsLive && s.Remaining > 1,
        Item.Handcuffs => !s.PlayerCuffed && !s.CuffsOn && s.Remaining > 1,
        Item.Handsaw => !s.SawActive && knowsLive,
        Item.BurnerPhone => s.Remaining > 2,
        Item.Inverter => knowsBlank,
        _ => false,
    };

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
