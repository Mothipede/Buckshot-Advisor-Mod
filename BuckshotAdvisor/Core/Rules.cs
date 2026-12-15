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
        Item.Cigarettes => s.HpOf(s.Turn) < s.MaxHp,
        // Racking a known blank on your own turn does what shooting yourself does (pop it, keep the turn)
        // but costs the beer. Unless a handsaw is primed: the beer keeps it primed, the blank would waste it.
        Item.Beer => s.Remaining > 0 && (s.Known[0] != ShellKnowledge.Blank || s.SawActive),
        Item.Handsaw => !s.SawActive,
        Item.Handcuffs => !s.IsCuffed(Other(s.Turn)),
        Item.BurnerPhone => AnyUnknownAfterCurrent(s) && UnknownShellsAreMixed(s),
        Item.Inverter => s.Remaining > 0,
        // At full HP the heal does nothing and the 50% chance of losing 1 HP remains: strictly worse than waiting.
        Item.ExpiredMedicine => s.HpOf(s.Turn) < s.MaxHp,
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

    public static List<(double P, GameState S)> Apply(GameState s, Move m) => m.Kind switch
    {
        MoveKind.ShootSelf => Shoot(PrepareShot(s, m), s.Turn),
        MoveKind.ShootOpponent => Shoot(PrepareShot(s, m), Other(s.Turn)),
        _ when m.Item == Item.Adrenaline => UseAdrenaline(s, m.Stolen!.Value),
        _ => UseOwnItem(s, m.Item!.Value),
    };

    // ----- shells -----

    /// <summary>
    /// Splits on the chambered shell's real type. In each result Known[0] is set and
    /// Live/Blank count real (post-inverter) types.
    /// </summary>
    public static List<(double P, GameState S)> RevealCurrent(GameState s)
    {
        if (s.Known[0] != ShellKnowledge.Unknown) return [(1, s.Clone())];

        double pLive = s.ChanceCurrentLive();
        var list = new List<(double, GameState)>(2);
        foreach (bool live in new[] { true, false })
        {
            double p = live ? pLive : 1 - pLive;
            if (p <= 0) continue;
            var n = s.Clone();
            if (n.CurrentInverted)
            {
                // Counts still hold the original type, which is the opposite of what fires.
                if (live) { n.Blank--; n.Live++; } else { n.Live--; n.Blank++; }
                n.CurrentInverted = false;
            }
            n.Known[0] = live ? ShellKnowledge.Live : ShellKnowledge.Blank;
            list.Add((p, n));
        }
        return list;
    }

    /// <summary>Removes the chambered shell, whose type must already be known.</summary>
    private static bool PopKnown(GameState n)
    {
        bool live = n.Known[0] == ShellKnowledge.Live;
        if (live) n.Live--; else n.Blank--;
        n.Known = n.Known[1..];
        n.CurrentInverted = false;
        n.DealerKnowsCurrent = false;
        return live;
    }

    /// <summary>Applies the Handsaw / Handcuffs that ride along with a shot.</summary>
    private static GameState PrepareShot(GameState s, Move m)
    {
        if (!m.WithSaw && !m.WithCuffs) return s;
        var n = s.Clone();
        var mine = n.ItemsOf(n.Turn);
        if (m.WithSaw) { mine[(int)Item.Handsaw]--; n.SawActive = true; }
        if (m.WithCuffs) { mine[(int)Item.Handcuffs]--; n.SetCuffed(Other(n.Turn), true); }
        return n;
    }

    private static List<(double, GameState)> Shoot(GameState s, Side target)
    {
        var outcomes = RevealCurrent(s);
        foreach (var (_, n) in outcomes)
        {
            bool live = PopKnown(n);
            int dmg = n.SawActive ? 2 : 1;
            n.SawActive = false;
            if (live) n.AddHp(target, -dmg);

            bool keepTurn = !live && target == n.Turn;
            if (!keepTurn) PassTurn(n);
        }
        return outcomes;
    }

    private static void PassTurn(GameState n)
    {
        var next = Other(n.Turn);
        if (n.IsCuffed(next))
            n.SetCuffed(next, false); // they skip this turn, the shooter goes again
        else
            n.Turn = next;
    }

    // ----- items -----

    private static List<(double, GameState)> UseOwnItem(GameState s, Item item)
    {
        var n = s.Clone();
        n.ItemsOf(n.Turn)[(int)item]--;
        return ItemEffect(n, item);
    }

    private static List<(double, GameState)> UseAdrenaline(GameState s, Item stolen)
    {
        var n = s.Clone();
        n.ItemsOf(n.Turn)[(int)Item.Adrenaline]--;
        n.ItemsOf(Other(n.Turn))[(int)stolen]--;
        return ItemEffect(n, stolen);
    }

    /// <summary>Applies an item's effect for the side whose turn it is. The item is already paid for.</summary>
    private static List<(double, GameState)> ItemEffect(GameState n, Item item)
    {
        switch (item)
        {
            case Item.MagnifyingGlass:
                if (n.Turn == Side.Dealer) n.DealerKnowsCurrent = true;
                return RevealCurrent(n);

            case Item.Cigarettes:
                n.AddHp(n.Turn, 1);
                return [(1, n)];

            case Item.Beer:
            {
                var outcomes = RevealCurrent(n);
                foreach (var (_, o) in outcomes) PopKnown(o);
                return outcomes;
            }

            case Item.Handsaw:
                n.SawActive = true;
                return [(1, n)];

            case Item.Handcuffs:
                n.SetCuffed(Other(n.Turn), true);
                return [(1, n)];

            case Item.Inverter:
                switch (n.Known[0])
                {
                    case ShellKnowledge.Live: n.Known[0] = ShellKnowledge.Blank; n.Live--; n.Blank++; break;
                    case ShellKnowledge.Blank: n.Known[0] = ShellKnowledge.Live; n.Blank--; n.Live++; break;
                    default: n.CurrentInverted = !n.CurrentInverted; break;
                }
                return [(1, n)];

            case Item.ExpiredMedicine:
            {
                var heal = n.Clone();
                heal.AddHp(heal.Turn, 2);
                n.AddHp(n.Turn, -1);
                return [(0.5, heal), (0.5, n)];
            }

            case Item.BurnerPhone:
                return BurnerPhone(n);

            default:
                return [(1, n)];
        }
    }

    /// <summary>Reveals one random shell that isn't chambered.</summary>
    private static List<(double, GameState)> BurnerPhone(GameState n)
    {
        var list = new List<(double, GameState)>();
        int others = n.Remaining - 1;
        if (others <= 0) return [(1, n)];

        int unknownLive = n.Live - n.KnownLiveCount();
        int unknownCount = n.Remaining - n.KnownLiveCount() - n.KnownBlankCount();
        double pLive = unknownCount == 0 ? 0 : (double)unknownLive / unknownCount;

        for (int pos = 1; pos < n.Remaining; pos++)
        {
            double pPos = 1.0 / others;
            if (n.Known[pos] != ShellKnowledge.Unknown)
            {
                list.Add((pPos, n.Clone()));
                continue;
            }
            foreach (bool live in new[] { true, false })
            {
                double p = pPos * (live ? pLive : 1 - pLive);
                if (p <= 0) continue;
                var o = n.Clone();
                o.Known[pos] = live ? ShellKnowledge.Live : ShellKnowledge.Blank;
                list.Add((p, o));
            }
        }
        return list;
    }
}
