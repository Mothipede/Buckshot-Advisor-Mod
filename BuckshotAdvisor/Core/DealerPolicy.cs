namespace BuckshotAdvisor.Core;

/// <summary>
/// An approximation of how the game's own dealer plays, for <see cref="DealerModel.Realistic"/>.
///
/// The real dealer is not a perfect player. Community testing (e.g. Steam discussion threads on the
/// dealer AI) agrees on the core: it decides from what IT knows, not what the player knows; with an
/// unknown shell it shoots the player when lives outnumber blanks, itself when blanks outnumber lives,
/// and flips a coin on a tie; when it knows the shell it shoots the player with a live (sawing it first)
/// and itself with a blank. Item habits below (heal when hurt, look before shooting, cuff when it can)
/// are the commonly reported ones. This is written from that public description, not from game code,
/// so treat it as a model: the advisor can show results under both this and the worst-case dealer.
///
/// The dealer's moves are returned one at a time (one item use, or a shot); the solver calls this again
/// after each item use.
/// </summary>
public static class DealerPolicy
{
    public static List<(double P, Move M)> Choose(GameState s)
    {
        var items = s.DealerItems;
        bool Has(Item i) => items[(int)i] > 0;
        Move Use(Item i) => new(MoveKind.UseItem, i);

        // Heal first.
        if (Has(Item.Cigarettes) && s.DealerHp < s.MaxHp) return [(1, Use(Item.Cigarettes))];
        if (Has(Item.ExpiredMedicine) && s.DealerHp > 1 && s.DealerHp <= s.MaxHp - 2) return [(1, Use(Item.ExpiredMedicine))];

        double pLive = DealerChanceLive(s);
        bool knows = pLive is 0 or 1;

        // Look at the shell when it can't tell.
        if (!knows && Has(Item.MagnifyingGlass)) return [(1, Use(Item.MagnifyingGlass))];

        // Cuff the player whenever there are shells left to use the extra turn on.
        bool canCuff = Has(Item.Handcuffs) && !s.PlayerCuffed && s.Remaining > 1;

        if (knows)
        {
            if (pLive == 1)
            {
                bool saw = Has(Item.Handsaw) && !s.SawActive;
                return [(1, new Move(MoveKind.ShootOpponent, WithSaw: saw, WithCuffs: canCuff))];
            }
            // A known blank: flip it into a live if it can, otherwise take the free turn.
            if (Has(Item.Inverter)) return [(1, Use(Item.Inverter))];
            return [(1, new Move(MoveKind.ShootSelf, WithCuffs: canCuff))];
        }

        // Unknown shell: rack it out with beer when blanks are the likelier result.
        if (Has(Item.Beer) && pLive < 0.5 && s.Remaining > 1) return [(1, Use(Item.Beer))];

        var atPlayer = new Move(MoveKind.ShootOpponent, WithCuffs: canCuff);
        var atSelf = new Move(MoveKind.ShootSelf, WithCuffs: canCuff);
        if (pLive > 0.5) return [(1, atPlayer)];
        if (pLive < 0.5) return [(1, atSelf)];
        return [(0.5, atPlayer), (0.5, atSelf)];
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
        if (s.Known[0] != ShellKnowledge.Unknown)
        {
            // Player knows it (and maybe inverted a known shell, which updated the counts). The dealer
            // still only has the counts, which already reflect any inverter use on a known shell.
            return p;
        }
        return s.CurrentInverted ? 1 - p : p;
    }
}
