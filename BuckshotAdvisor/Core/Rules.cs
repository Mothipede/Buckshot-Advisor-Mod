namespace BuckshotAdvisor.Core;

/// <summary>Game rules: turns a state plus a move into weighted outcome states.</summary>
public static class Rules
{
    // The side that isn't s (player <-> dealer).
    public static Side Other(Side s) => s == Side.Player ? Side.Dealer : Side.Player;

    /// <summary>Filters out moves that can't change anything, so the search stays small.</summary>
    public static bool IsUseful(GameState s, Item item) => item switch
    {
        // Pointless when the counts already settle the chambered shell.
        Item.MagnifyingGlass => s.Remaining > 0 && s.ChanceCurrentLive() is > 0 and < 1,
        // Only worth smoking when it actually heals.
        Item.Cigarettes => s.HpOf(s.Turn) < s.MaxHp && !s.CannotHeal(s.Turn),
        // Racking a known blank on your own turn does what shooting yourself does (pop it, keep the turn)
        // but costs the beer. Unless a handsaw is primed: the beer keeps it primed, the blank would waste it.
        Item.Beer => s.Remaining > 0 && (s.Known[0] != ShellKnowledge.Blank || s.SawActive),
        // A second saw can't stack, so only when none is primed.
        Item.Handsaw => !s.SawActive,
        // Cuffs only work if the other side isn't already cuffed (or still wearing them).
        Item.Handcuffs => !s.IsCuffed(Other(s.Turn)) && !s.CuffsOn,
        // The phone only helps if some later shell is still unknown and could be either type.
        Item.BurnerPhone => AnyUnknownAfterCurrent(s) && UnknownShellsAreMixed(s),
        // Any shell in the chamber can be flipped.
        Item.Inverter => s.Remaining > 0,
        // At full HP the heal does nothing and the 50% chance of losing 1 HP remains: strictly worse than waiting.
        Item.ExpiredMedicine => s.HpOf(s.Turn) < s.MaxHp && !s.CannotHeal(s.Turn),
        // Adrenaline and anything else isn't a move by itself.
        _ => false,
    };

    /// <summary>
    /// Whether the game lets the side to move use <paramref name="item"/> at all, even to no effect.
    /// Wider than <see cref="IsUseful"/>: used for item uses whose only point is that the other side
    /// can't steal the item, and for steals, which always take the item off the other side.
    /// </summary>
    public static bool CanUse(GameState s, Item item) => item switch
    {
        // These all act on the chambered shell, so the gun has to be loaded.
        Item.MagnifyingGlass or Item.Beer or Item.Inverter or Item.BurnerPhone => s.Remaining > 0,
        // Healing items can always be used, even when they won't heal.
        Item.Cigarettes or Item.ExpiredMedicine => true,
        Item.Handsaw => !s.SawActive,
        Item.Handcuffs => !s.IsCuffed(Other(s.Turn)) && !s.CuffsOn,
        _ => false,
    };

    /// <summary>True when the shells the player hasn't identified could still be either type.</summary>
    private static bool UnknownShellsAreMixed(GameState s)
    {
        // Live shells left minus the ones already known.
        int unknownLive = s.Live - s.KnownLiveCount();
        // Same for blanks.
        int unknownBlank = s.Blank - s.KnownBlankCount();
        return unknownLive > 0 && unknownBlank > 0;
    }

    // True when some shell after the chambered one is still unidentified.
    private static bool AnyUnknownAfterCurrent(GameState s)
    {
        for (int i = 1; i < s.Known.Length; i++)
            if (s.Known[i] == ShellKnowledge.Unknown) return true;
        return false;
    }

    /// <summary>
    /// The weighted outcomes of a move. The input is never changed. To keep the search cheap, outcomes
    /// may share Known and item arrays with the input and with each other (an outcome gets its own copy
    /// of any array it changes), so treat them as read-only, or <see cref="GameState.Clone"/> one first.
    /// </summary>
    public static List<(double P, GameState S)> Apply(GameState s, Move m) => m.Kind switch
    {
        // Shooting yourself or the other side both go through Shoot.
        MoveKind.ShootSelf => Shoot(s, m, s.Turn),
        MoveKind.ShootOpponent => Shoot(s, m, Other(s.Turn)),
        // Adrenaline steals an item from the other side and uses it right away.
        _ when m.Item == Item.Adrenaline => UseAdrenaline(s, m.Stolen!.Value),
        // Any other item comes from the mover's own tray.
        _ => UseOwnItem(s, m.Item!.Value),
    };

    // ----- shells -----

    /// <summary>
    /// Splits on the chambered shell's real type. In each result Known[0] is set and
    /// Live/Blank count real (post-inverter) types. The results are independent copies.
    /// </summary>
    public static List<(double P, GameState S)> RevealCurrent(GameState s)
    {
        // pop: false means the shell stays chambered, it's only revealed.
        var list = Resolve(s, pop: false);
        // Give each outcome its own copy so callers can change it freely.
        for (int i = 0; i < list.Count; i++) list[i] = (list[i].P, list[i].S.Clone());
        return list;
    }

    /// <summary>
    /// Splits on the chambered shell's real type, live first. Each outcome is a shallow copy of
    /// <paramref name="s"/> with its own Known (see <see cref="Child"/>); s is not changed.
    /// </summary>
    private static List<(double P, GameState S)> Resolve(GameState s, bool pop)
    {
        // Already known: there's only one outcome.
        var known = s.Known[0];
        if (known != ShellKnowledge.Unknown)
            return [(1, pop ? Child(s, known == ShellKnowledge.Live, pop) : s.ShallowClone())];

        // Otherwise branch on live vs blank with their chances.
        double pLive = s.ChanceCurrentLive();
        var list = new List<(double P, GameState S)>(2);
        if (pLive > 0) list.Add((pLive, Child(s, true, pop)));
        if (1 - pLive > 0) list.Add((1 - pLive, Child(s, false, pop)));
        return list;
    }

    /// <summary>
    /// <paramref name="s"/> once the chambered shell turned out <paramref name="live"/>: with
    /// <paramref name="pop"/> the shell is removed, otherwise Known[0] is set. Live/Blank count real
    /// (post-inverter) types. Shares the item arrays with s; Known is always a new array.
    /// </summary>
    private static GameState Child(GameState s, bool live, bool pop)
    {
        var n = s.ShallowClone();
        // An inverter flipped the shell before anyone saw it.
        if (s.CurrentInverted && s.Known[0] == ShellKnowledge.Unknown)
        {
            // Counts still hold the original type, which is the opposite of what fires.
            if (live) { n.Blank--; n.Live++; } else { n.Live--; n.Blank++; }
        }
        // Once the type is settled the pending flip is used up.
        n.CurrentInverted = false;
        // The shell leaves the gun (fired or racked).
        if (pop)
        {
            // Take it off the counts and drop it from the front of Known.
            if (live) n.Live--; else n.Blank--;
            n.Known = s.Known.Length <= 1 ? [] : s.Known[1..];
            // The dealer's peek was about this shell, so it no longer counts.
            n.DealerKnowsCurrent = false;
        }
        else
        {
            // The shell stays in: just record what it is.
            var k = (ShellKnowledge[])s.Known.Clone();
            k[0] = live ? ShellKnowledge.Live : ShellKnowledge.Blank;
            n.Known = k;
        }
        return n;
    }

    private static List<(double P, GameState S)> Shoot(GameState s, Move m, Side target)
    {
        // Handsaw / Handcuffs (and spare cigarettes) ride along with the shot: pay for them once; the
        // outcomes share the tray.
        int[]? mine = null;
        if (m.WithSaw || m.WithCuffs || m.WithSmoke)
        {
            mine = (int[])s.ItemsOf(s.Turn).Clone();
            if (m.WithSaw) mine[(int)Item.Handsaw]--;
            if (m.WithCuffs) mine[(int)Item.Handcuffs]--;
            // Only offered when the cigarette can't heal: it's smoked so it can't be stolen.
            if (m.WithSmoke) mine[(int)Item.Cigarettes]--;
        }

        // Known chambered shell: a single, certain outcome.
        var known = s.Known[0];
        if (known != ShellKnowledge.Unknown)
            return [(1, Shot(s, m, target, known == ShellKnowledge.Live, mine))];

        // Unknown: one outcome for live, one for blank.
        double pLive = s.ChanceCurrentLive();
        var list = new List<(double P, GameState S)>(2);
        if (pLive > 0) list.Add((pLive, Shot(s, m, target, true, mine)));
        if (1 - pLive > 0) list.Add((1 - pLive, Shot(s, m, target, false, mine)));
        return list;
    }

    private static GameState Shot(GameState s, Move m, Side target, bool live, int[]? mine)
    {
        // The shell is fired, so it leaves the gun.
        var n = Child(s, live, pop: true);
        // Pay for the items that rode along with the shot.
        if (mine != null)
        {
            // Hand the trimmed tray to whoever is shooting.
            if (n.Turn == Side.Player) n.PlayerItems = mine; else n.DealerItems = mine;
            if (m.WithCuffs) n.SetCuffed(Other(n.Turn), true);
        }
        // A primed handsaw doubles the damage.
        int dmg = s.SawActive || m.WithSaw ? 2 : 1;
        // The saw and the medicine flag only last for one shot.
        n.SawActive = false;
        n.DealerTookMedicine = false;
        // Blanks do no damage.
        if (live) n.AddHp(target, -dmg);

        // A blank at yourself keeps your turn; anything else passes it.
        bool keepTurn = !live && target == n.Turn;
        if (!keepTurn) PassTurn(n);
        return n;
    }

    // Hands the turn over, unless the next side is cuffed.
    private static void PassTurn(GameState n)
    {
        var next = Other(n.Turn);
        if (n.IsCuffed(next))
        {
            n.SetCuffed(next, false); // they skip this turn, the shooter goes again
            n.CuffsOn = true;         // ...but the cuffs stay on until their next turn
        }
        else
        {
            n.Turn = next;
            n.CuffsOn = false;
        }
    }

    // ----- items -----

    /// <summary>A shallow copy whose item tray for <paramref name="side"/> is its own, to change.</summary>
    private static int[] OwnItems(GameState n, Side side)
    {
        var copy = (int[])n.ItemsOf(side).Clone();
        if (side == Side.Player) n.PlayerItems = copy; else n.DealerItems = copy;
        return copy;
    }

    private static List<(double P, GameState S)> UseOwnItem(GameState s, Item item)
    {
        // Pay for the item, then apply what it does.
        var n = s.ShallowClone();
        OwnItems(n, n.Turn)[(int)item]--;
        return ItemEffect(n, item);
    }

    private static List<(double P, GameState S)> UseAdrenaline(GameState s, Item stolen)
    {
        // Pay one adrenaline from the mover's tray...
        var n = s.ShallowClone();
        OwnItems(n, n.Turn)[(int)Item.Adrenaline]--;
        // ...take the stolen item off the other side's tray...
        OwnItems(n, Other(n.Turn))[(int)stolen]--;
        // ...and use it as if it were the mover's own.
        return ItemEffect(n, stolen);
    }

    /// <summary>
    /// Applies an item's effect for the side whose turn it is. The item is already paid for. n is a
    /// shallow copy owned by the caller: its item trays are its own, but Known may be shared.
    /// </summary>
    private static List<(double P, GameState S)> ItemEffect(GameState n, Item item)
    {
        switch (item)
        {
            case Item.MagnifyingGlass:
                // Remember the dealer saw the shell, so its policy can use that.
                if (n.Turn == Side.Dealer) n.DealerKnowsCurrent = true;
                // Splits on what the glass shows; the shell stays in.
                return Resolve(n, pop: false);

            case Item.Cigarettes:
                // One HP back.
                n.AddHp(n.Turn, 1);
                return [(1, n)];

            case Item.Beer:
                // Racks the chambered shell out without firing it.
                return Resolve(n, pop: true);

            case Item.Handsaw:
                // Next shot does double damage.
                n.SawActive = true;
                return [(1, n)];

            case Item.Handcuffs:
                // The other side skips its next turn.
                n.SetCuffed(Other(n.Turn), true);
                return [(1, n)];

            case Item.Inverter:
                // A dealer that knew the shell (it only inverts a known blank) knows it after the swap
                // too, and shoots accordingly. Its next move shows what the shell is, so the player may
                // as well know it here: the shell is fired or racked before the player moves again.
                if (n.Turn == Side.Dealer && n.Known[0] == ShellKnowledge.Unknown && DealerPolicy.KnowsShell(n))
                {
                    bool wasLive = DealerPolicy.DealerChanceLive(n) >= 1;
                    n.Known = (ShellKnowledge[])n.Known.Clone();
                    // Counts hold the original type (an earlier, unknown inversion is folded in first).
                    if (n.CurrentInverted) { if (wasLive) { n.Blank--; n.Live++; } else { n.Live--; n.Blank++; } }
                    n.CurrentInverted = false;
                    n.Known[0] = wasLive ? ShellKnowledge.Live : ShellKnowledge.Blank;
                }
                if (n.Turn == Side.Dealer && n.Known[0] != ShellKnowledge.Unknown && DealerPolicy.KnowsShell(n))
                    n.DealerKnowsCurrent = true;
                // Flip the shell: a known type just swaps, an unknown one is marked as flipped.
                switch (n.Known[0])
                {
                    case ShellKnowledge.Live:
                        n.Known = (ShellKnowledge[])n.Known.Clone();
                        n.Known[0] = ShellKnowledge.Blank; n.Live--; n.Blank++;
                        break;
                    case ShellKnowledge.Blank:
                        n.Known = (ShellKnowledge[])n.Known.Clone();
                        n.Known[0] = ShellKnowledge.Live; n.Blank--; n.Live++;
                        break;
                    default: n.CurrentInverted = !n.CurrentInverted; break;
                }
                return [(1, n)];

            case Item.ExpiredMedicine:
            {
                // Lets the dealer policy know it just gambled on medicine.
                if (n.Turn == Side.Dealer) n.DealerTookMedicine = true;
                // Two equally likely outcomes: +2 HP, or -1 HP.
                var heal = n.ShallowClone();
                heal.AddHp(heal.Turn, 2);
                n.AddHp(n.Turn, -1);
                return [(0.5, heal), (0.5, n)];
            }

            case Item.BurnerPhone:
                // The dealer's call teaches the player nothing, and outside endless mode the dealer
                // doesn't act on it either.
                return n.Turn == Side.Player ? BurnerPhone(n) : [(1, n)];

            default:
                return [(1, n)];
        }
    }

    /// <summary>Reveals one random shell that isn't chambered.</summary>
    private static List<(double P, GameState S)> BurnerPhone(GameState n)
    {
        // Shells the phone could talk about (everything but the chambered one).
        int others = n.Remaining - 1;
        // Nothing after the current shell: the call says nothing.
        if (others <= 0) return [(1, n)];

        // Chance an unknown shell is live.
        n.CountUnknown(out int unknownLive, out int unknownCount);
        double pLive = unknownCount == 0 ? 0 : (double)unknownLive / unknownCount;
        // Each later position is equally likely to be the one revealed.
        double pPos = 1.0 / others;

        var list = new List<(double P, GameState S)>(2 * others);
        for (int pos = 1; pos < n.Remaining; pos++)
        {
            // Already known: the call tells nothing new.
            if (n.Known[pos] != ShellKnowledge.Unknown)
            {
                list.Add((pPos, n.ShallowClone()));
                continue;
            }
            // Unknown position: one outcome for live, one for blank.
            for (int i = 0; i < 2; i++)
            {
                bool live = i == 0;
                double p = pPos * (live ? pLive : 1 - pLive);
                if (p <= 0) continue;
                var o = n.ShallowClone();
                var k = (ShellKnowledge[])n.Known.Clone();
                k[pos] = live ? ShellKnowledge.Live : ShellKnowledge.Blank;
                o.Known = k;
                list.Add((p, o));
            }
        }
        return list;
    }
}
