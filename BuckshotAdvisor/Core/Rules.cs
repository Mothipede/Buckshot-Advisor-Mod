namespace BuckshotAdvisor.Core;

/// <summary>Game rules: turns a state plus a move into weighted outcome states.</summary>
public static class Rules
{
    public static Side Other(Side s) => s == Side.Player ? Side.Dealer : Side.Player;

    /// <summary>Filters out moves that can't change anything, so the search stays small.</summary>
    public static bool IsUseful(GameState s, Item item) => item switch
    {
        // Pointless when the counts already settle the chambered shell.
        Item.MagnifyingGlass => s.Remaining > 0 && s.ChanceCurrentLive() is > 0 and < 1,
        Item.Cigarettes => s.HpOf(s.Turn) < s.MaxHp && !s.CannotHeal(s.Turn),
        // Racking a known blank on your own turn does what shooting yourself does (pop it, keep the turn)
        // but costs the beer. Unless a handsaw is primed: the beer keeps it primed, the blank would waste it.
        Item.Beer => s.Remaining > 0 && (s.Known[0] != ShellKnowledge.Blank || s.SawActive),
        Item.Handsaw => !s.SawActive,
        Item.Handcuffs => !s.IsCuffed(Other(s.Turn)) && !s.CuffsOn,
        Item.BurnerPhone => AnyUnknownAfterCurrent(s) && UnknownShellsAreMixed(s),
        Item.Inverter => s.Remaining > 0,
        // At full HP the heal does nothing and the 50% chance of losing 1 HP remains: strictly worse than waiting.
        Item.ExpiredMedicine => s.HpOf(s.Turn) < s.MaxHp && !s.CannotHeal(s.Turn),
        _ => false,
    };

    /// <summary>
    /// Whether the game lets the side to move use <paramref name="item"/> at all, even to no effect.
    /// Wider than <see cref="IsUseful"/>: used for item uses whose only point is that the other side
    /// can't steal the item, and for steals, which always take the item off the other side.
    /// </summary>
    public static bool CanUse(GameState s, Item item) => item switch
    {
        Item.MagnifyingGlass or Item.Beer or Item.Inverter or Item.BurnerPhone => s.Remaining > 0,
        Item.Cigarettes or Item.ExpiredMedicine => true,
        Item.Handsaw => !s.SawActive,
        Item.Handcuffs => !s.IsCuffed(Other(s.Turn)) && !s.CuffsOn,
        _ => false,
    };

    /// <summary>True when the shells the player hasn't identified could still be either type.</summary>
    private static bool UnknownShellsAreMixed(GameState s)
    {
        int unknownLive = s.Live - s.KnownLiveCount();
        int unknownBlank = s.Blank - s.KnownBlankCount();
        return unknownLive > 0 && unknownBlank > 0;
    }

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
        MoveKind.ShootSelf => Shoot(s, m, s.Turn),
        MoveKind.ShootOpponent => Shoot(s, m, Other(s.Turn)),
        _ when m.Item == Item.Adrenaline => UseAdrenaline(s, m.Stolen!.Value),
        _ => UseOwnItem(s, m.Item!.Value),
    };

    // ----- shells -----

    /// <summary>
    /// Splits on the chambered shell's real type. In each result Known[0] is set and
    /// Live/Blank count real (post-inverter) types. The results are independent copies.
    /// </summary>
    public static List<(double P, GameState S)> RevealCurrent(GameState s)
    {
        var list = Resolve(s, pop: false);
        for (int i = 0; i < list.Count; i++) list[i] = (list[i].P, list[i].S.Clone());
        return list;
    }

    /// <summary>
    /// Splits on the chambered shell's real type, live first. Each outcome is a shallow copy of
    /// <paramref name="s"/> with its own Known (see <see cref="Child"/>); s is not changed.
    /// </summary>
    private static List<(double P, GameState S)> Resolve(GameState s, bool pop)
    {
        var known = s.Known[0];
        if (known != ShellKnowledge.Unknown)
            return [(1, pop ? Child(s, known == ShellKnowledge.Live, pop) : s.ShallowClone())];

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
        if (s.CurrentInverted && s.Known[0] == ShellKnowledge.Unknown)
        {
            // Counts still hold the original type, which is the opposite of what fires.
            if (live) { n.Blank--; n.Live++; } else { n.Live--; n.Blank++; }
        }
        n.CurrentInverted = false;
        if (pop)
        {
            if (live) n.Live--; else n.Blank--;
            n.Known = s.Known.Length <= 1 ? [] : s.Known[1..];
            n.DealerKnowsCurrent = false;
        }
        else
        {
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

        var known = s.Known[0];
        if (known != ShellKnowledge.Unknown)
            return [(1, Shot(s, m, target, known == ShellKnowledge.Live, mine))];

        double pLive = s.ChanceCurrentLive();
        var list = new List<(double P, GameState S)>(2);
        if (pLive > 0) list.Add((pLive, Shot(s, m, target, true, mine)));
        if (1 - pLive > 0) list.Add((1 - pLive, Shot(s, m, target, false, mine)));
        return list;
    }

    private static GameState Shot(GameState s, Move m, Side target, bool live, int[]? mine)
    {
        var n = Child(s, live, pop: true);
        if (mine != null)
        {
            if (n.Turn == Side.Player) n.PlayerItems = mine; else n.DealerItems = mine;
            if (m.WithCuffs) n.SetCuffed(Other(n.Turn), true);
        }
        int dmg = s.SawActive || m.WithSaw ? 2 : 1;
        n.SawActive = false;
        n.DealerTookMedicine = false;
        if (live) n.AddHp(target, -dmg);

        bool keepTurn = !live && target == n.Turn;
        if (!keepTurn) PassTurn(n);
        return n;
    }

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
        var n = s.ShallowClone();
        OwnItems(n, n.Turn)[(int)item]--;
        return ItemEffect(n, item);
    }

    private static List<(double P, GameState S)> UseAdrenaline(GameState s, Item stolen)
    {
        var n = s.ShallowClone();
        OwnItems(n, n.Turn)[(int)Item.Adrenaline]--;
        OwnItems(n, Other(n.Turn))[(int)stolen]--;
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
                if (n.Turn == Side.Dealer) n.DealerKnowsCurrent = true;
                return Resolve(n, pop: false);

            case Item.Cigarettes:
                n.AddHp(n.Turn, 1);
                return [(1, n)];

            case Item.Beer:
                return Resolve(n, pop: true);

            case Item.Handsaw:
                n.SawActive = true;
                return [(1, n)];

            case Item.Handcuffs:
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
                if (n.Turn == Side.Dealer) n.DealerTookMedicine = true;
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
        int others = n.Remaining - 1;
        if (others <= 0) return [(1, n)];

        n.CountUnknown(out int unknownLive, out int unknownCount);
        double pLive = unknownCount == 0 ? 0 : (double)unknownLive / unknownCount;
        double pPos = 1.0 / others;

        var list = new List<(double P, GameState S)>(2 * others);
        for (int pos = 1; pos < n.Remaining; pos++)
        {
            if (n.Known[pos] != ShellKnowledge.Unknown)
            {
                list.Add((pPos, n.ShallowClone()));
                continue;
            }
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
