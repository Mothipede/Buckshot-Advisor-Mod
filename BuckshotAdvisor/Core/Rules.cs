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
        // Only worth smoking when it actually heals. At full HP medicine's heal does nothing and the 50%
        // chance of losing 1 HP remains: strictly worse than waiting.
        Item.Cigarettes or Item.ExpiredMedicine => s.HpOf(s.Turn) < s.MaxHp && !s.CannotHeal(s.Turn),
        // Racking a known blank on your own turn does what shooting yourself does (pop it, keep the turn)
        // but costs the beer. Unless a handsaw is primed: the beer keeps it primed, the blank would waste it.
        Item.Beer => s.Remaining > 0 && (s.Known[0] != ShellKnowledge.Blank || s.SawActive),
        // The phone only helps if some later shell is still unknown and could be either type.
        Item.BurnerPhone => AnyUnknownAfterCurrent(s) && UnknownShellsAreMixed(s),
        // A second saw can't stack, cuffs only work if the other side isn't already cuffed (or still
        // wearing them), and any shell in the chamber can be flipped: whenever the game allows it.
        Item.Handsaw or Item.Handcuffs or Item.Inverter => CanUse(s, item),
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
        // Live shells not yet placed, and every shell not yet placed: the rest of those are blank.
        s.CountUnknown(out int unknownLive, out int unknownCount);
        return unknownLive > 0 && unknownCount - unknownLive > 0;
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
    public static List<(double P, GameState S)> Apply(GameState s, Move m)
    {
        // A pool of its own, never reused: the outcomes stay the caller's.
        var pool = new SearchPool();
        Apply(s, m, pool);
        return pool.Outcomes;
    }

    /// <summary>The same for the search: adds the outcomes to the pool, which owns them.</summary>
    internal static void Apply(GameState s, Move m, SearchPool pool)
    {
        int first = pool.Outcomes.Count;
        ApplyCore(s, m, pool);
        if (s.RealDealer && s.Turn == Side.Dealer)
        {
            // What he counts before he moves, less the one he smokes.
            int cigs = s.DealerItems[(int)Item.Cigarettes] + (s.DealerItems[(int)Item.Adrenaline] > 0 ? s.PlayerItems[(int)Item.Cigarettes] : 0);
            if (m.Kind == MoveKind.UseItem && (m.Item == Item.Cigarettes || m.Stolen == Item.Cigarettes)) cigs--;
            for (int i = first; i < pool.Outcomes.Count; i++) pool.Outcomes[i].S.DealerSawCigs = cigs > 0;
        }
        else if (s.DealerSawCigs && s.Turn == Side.Player && m.Stolen == Item.Cigarettes)
            for (int i = first; i < pool.Outcomes.Count; i++) pool.Outcomes[i].S.DealerSawCigs = StillSeesCigs(s);
    }

    /// <summary>
    /// Whether a dealer who remembers cigarettes (<see cref="GameState.DealerSawCigs"/>) still does once the
    /// player steals a pack of his: the game takes it out of the list he checks before medicine.
    /// (A pack of the player's he may have counted while holding adrenaline is left out: he rarely has.)
    /// <paramref name="s"/> is the table before the steal.
    /// </summary>
    internal static bool StillSeesCigs(GameState s) =>
        s.DealerItems[(int)Item.Cigarettes] > 1;

    private static void ApplyCore(GameState s, Move m, SearchPool pool)
    {
        // Shooting yourself or the other side both go through Shoot.
        if (m.Kind == MoveKind.ShootSelf) Shoot(s, m, s.Turn, pool);
        else if (m.Kind == MoveKind.ShootOpponent) Shoot(s, m, Other(s.Turn), pool);
        // Adrenaline steals an item from the other side and uses it right away.
        else if (m.Item == Item.Adrenaline) UseAdrenaline(s, m.Stolen!.Value, pool);
        // Any other item comes from the mover's own tray.
        else UseOwnItem(s, m.Item!.Value, pool);
    }

    /// <summary>
    /// Double or nothing: whether his phone call tells him the chambered shell, directly or because it
    /// named the last other shell of a kind. The shell is settled here; it leaves the gun before the player moves.
    /// </summary>
    public static List<(double P, GameState S)> Remember(GameState s)
    {
        var pool = new SearchPool();
        Remember(s, pool);
        return pool.Outcomes;
    }

    /// <summary>
    /// <paramref name="again"/>: he already tried to place this shell and made one more call, so the earlier
    /// call didn't name it. The two together can still leave only one kind for it.
    /// </summary>
    internal static void Remember(GameState s, SearchPool pool, bool again = false)
    {
        // Each call named one of the next so many shells, each as likely, except one he can't have named.
        int last = s.DealerCall, earlier = s.DealerEarlierCall;
        bool all = last == GameState.KnowsAll, missedEarlier = s.DealerMissedOnly, missedLast = missedEarlier && !again;
        double each = last > 0 ? 1.0 / Math.Max(1, last - (missedLast ? 1 : 0)) : 0;
        double eachEarlier = earlier > 0 ? 1.0 / Math.Max(1, earlier - (missedEarlier ? 1 : 0)) : 0;
        // One outcome for each type the shell can be, settled again below for what he knows about it.
        var list = pool.Outcomes;
        int first = list.Count;
        Resolve(s, pop: false, pool);
        var (one, two) = (list[first], list.Count - first > 1 ? list[first + 1] : default);
        list.RemoveRange(first, list.Count - first);
        Split(one.P, one.S);
        if (two.S != null) Split(two.P, two.S);

        void Split(double p, GameState n)
        {
            int others = n.Known[0] == ShellKnowledge.Live ? n.Blank : n.Live, same = n.Remaining - others;
            n.DealerThought = true;
            // The chance that a call named this shell. A call made on this shell can't, nor can one that left him
            // unsure if this is the only shell of its kind.
            bool only = same == 1 && others > 1;
            double direct = s.Remaining <= last && !(missedLast && only) ? each : 0;
            double directEarlier = !again && s.Remaining <= earlier && !(missedEarlier && only) ? eachEarlier : 0;
            // The calls named every shell of the other kind, which leaves this one's kind certain.
            double sole = others == 1 && !missedLast ? each : 0, soleEarlier = others == 1 && !missedEarlier ? eachEarlier : 0;
            double both = others == 2 ? 2 * each * eachEarlier : 0;
            double byCount = all ? 1 : Math.Min(1, sole + soleEarlier - sole * soleEarlier + both);
            // Otherwise a call may have named this shell; one that didn't named one of the others.
            double other = Math.Max(0, 1 - direct - sole), otherEarlier = Math.Max(0, 1 - directEarlier - soleEarlier);
            int left = direct > 0 ? last - 1 : last, leftEarlier = directEarlier > 0 ? earlier - 1 : earlier;
            bool missed = s.DealerMissedOnly || others == 1;
            Add(byCount, GameState.KnowsAll, 0, true);
            if (all) return;
            Add(direct * directEarlier, 0, 0, true);
            Add(direct * otherEarlier, leftEarlier, 0, true);
            Add(other * directEarlier, left, 0, true);
            Add(other * otherEarlier - both, left, leftEarlier, false);

            void Add(double chance, int call, int callEarlier, bool knows)
            {
                if (chance <= 1e-12) return;
                if (call == 0) (call, callEarlier) = (callEarlier, 0);
                var o = pool.Copy(n);
                (o.DealerCall, o.DealerEarlierCall) = (call, callEarlier);
                o.DealerMissedOnly = missed && call is > 0 and < GameState.KnowsAll;
                if (knows) o.DealerKnowsCurrent = true;
                list.Add((p * chance, o));
            }
        }
    }

    // ----- shells -----

    /// <summary>The position once the chambered shell's real type is settled, one outcome for each type it can be.</summary>
    internal static void Settle(GameState s, SearchPool pool) => Resolve(s, pop: false, pool);

    /// <summary>
    /// Splits on the chambered shell's real type, live first. Each outcome is a shallow copy of
    /// <paramref name="s"/> with its own Known (see <see cref="Child"/>); s is not changed.
    /// </summary>
    private static void Resolve(GameState s, bool pop, SearchPool pool)
    {
        // Already known: there's only one outcome.
        var known = s.Known[0];
        if (known != ShellKnowledge.Unknown)
        {
            pool.Outcomes.Add((1, pop ? Child(s, known == ShellKnowledge.Live, pop, pool) : pool.Copy(s)));
            return;
        }

        // Otherwise branch on live vs blank with their chances.
        double pLive = s.ChanceCurrentLive();
        if (pLive > 0) pool.Outcomes.Add((pLive, Child(s, true, pop, pool)));
        if (1 - pLive > 0) pool.Outcomes.Add((1 - pLive, Child(s, false, pop, pool)));
    }

    /// <summary>
    /// <paramref name="s"/> once the chambered shell turned out <paramref name="live"/>: with
    /// <paramref name="pop"/> the shell is removed, otherwise Known[0] is set. Live/Blank count real
    /// (post-inverter) types. Shares the item arrays with s; Known is always a new array.
    /// </summary>
    private static GameState Child(GameState s, bool live, bool pop, SearchPool pool)
    {
        var n = pool.Copy(s);
        // An inverter flipped the shell before anyone saw it.
        if (s.CurrentInverted && s.Known[0] == ShellKnowledge.Unknown)
        {
            // Counts still hold the original type, which is the opposite of what fires.
            n.Recount(live);
        }
        // Once the type is settled the pending flip is used up.
        n.CurrentInverted = false;
        // The shell leaves the gun (fired or racked).
        if (pop)
        {
            // Take it off the counts and drop it from the front of Known.
            if (live) n.Live--; else n.Blank--;
            n.Known = pool.Copy(s.Known.AsSpan(1));
            // The dealer's peek was about this shell, so it no longer counts.
            n.DealerKnowsCurrent = false;
            n.DealerThought = false;
        }
        else
        {
            // The shell stays in: just record what it is.
            var k = pool.Copy(s.Known);
            k[0] = live ? ShellKnowledge.Live : ShellKnowledge.Blank;
            n.Known = k;
        }
        return n;
    }

    private static void Shoot(GameState s, Move m, Side target, SearchPool pool)
    {
        // Handsaw / Handcuffs (and spare cigarettes) ride along with the shot: pay for them once; the
        // outcomes share the tray.
        int[]? mine = null;
        if (m.WithSaw || m.WithCuffs || m.WithSmoke)
        {
            mine = pool.Copy(s.ItemsOf(s.Turn));
            if (m.WithSaw) mine[(int)Item.Handsaw]--;
            if (m.WithCuffs) mine[(int)Item.Handcuffs]--;
            // Only offered when the cigarette can't heal: it's smoked so it can't be stolen.
            if (m.WithSmoke) mine[(int)Item.Cigarettes]--;
        }

        // Known chambered shell: a single, certain outcome.
        var known = s.Known[0];
        if (known != ShellKnowledge.Unknown)
        {
            pool.Outcomes.Add((1, Shot(s, m, target, known == ShellKnowledge.Live, mine, pool)));
            return;
        }

        // Unknown: one outcome for live, one for blank.
        double pLive = s.ChanceCurrentLive();
        if (pLive > 0) pool.Outcomes.Add((pLive, Shot(s, m, target, true, mine, pool)));
        if (1 - pLive > 0) pool.Outcomes.Add((1 - pLive, Shot(s, m, target, false, mine, pool)));
    }

    private static GameState Shot(GameState s, Move m, Side target, bool live, int[]? mine, SearchPool pool)
    {
        // The shell is fired, so it leaves the gun.
        var n = Child(s, live, pop: true, pool);
        // Pay for the items that rode along with the shot.
        if (mine != null)
        {
            // Hand the trimmed tray to whoever is shooting.
            if (n.Turn == Side.Player) n.PlayerItems = mine; else n.DealerItems = mine;
            if (m.WithSaw) n.Spend(n.Turn, Item.Handsaw);
            if (m.WithCuffs) n.Spend(n.Turn, Item.Handcuffs);
            if (m.WithSmoke) n.Spend(n.Turn, Item.Cigarettes);
            if (m.WithCuffs) n.SetCuffed(Other(n.Turn), true);
        }
        // A primed handsaw doubles the damage.
        int dmg = s.SawActive || m.WithSaw ? 2 : 1;
        // The saw and the medicine flag only last for one shot.
        n.SawActive = false;
        n.DealerTookMedicine = false;
        n.DealerAimSelf = false;
        // Blanks do no damage.
        if (live) n.AddHp(target, -dmg);

        // A blank at yourself keeps your turn; anything else passes it.
        bool keepTurn = !live && target == n.Turn;
        if (!keepTurn) PassTurn(n);
        return n;
    }

    // Hands the turn over, unless the next side is cuffed.
    internal static void PassTurn(GameState n)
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
    private static int[] OwnItems(GameState n, Side side, SearchPool pool)
    {
        var copy = pool.Copy(n.ItemsOf(side));
        if (side == Side.Player) n.PlayerItems = copy; else n.DealerItems = copy;
        return copy;
    }

    private static void UseOwnItem(GameState s, Item item, SearchPool pool)
    {
        // Pay for the item, then apply what it does.
        var n = pool.Copy(s);
        OwnItems(n, n.Turn, pool)[(int)item]--;
        n.Spend(n.Turn, item);
        ItemEffect(n, item, pool);
    }

    private static void UseAdrenaline(GameState s, Item stolen, SearchPool pool)
    {
        // Pay one adrenaline from the mover's tray...
        var n = pool.Copy(s);
        OwnItems(n, n.Turn, pool)[(int)Item.Adrenaline]--;
        n.Spend(n.Turn, Item.Adrenaline);
        // ...take the stolen item off the other side's tray...
        OwnItems(n, Other(n.Turn), pool)[(int)stolen]--;
        n.Spend(Other(n.Turn), stolen);
        // ...and use it as if it were the mover's own.
        ItemEffect(n, stolen, pool);
    }

    /// <summary>
    /// Applies an item's effect for the side whose turn it is. The item is already paid for. n is a
    /// shallow copy owned by the caller: its item trays are its own, but Known may be shared.
    /// </summary>
    private static void ItemEffect(GameState n, Item item, SearchPool pool)
    {
        switch (item)
        {
            case Item.MagnifyingGlass:
                // Remember the dealer saw the shell, so its policy can use that.
                if (n.Turn == Side.Dealer) n.DealerKnowsCurrent = true;
                // Splits on what the glass shows; the shell stays in.
                Resolve(n, pop: false, pool);
                return;

            case Item.Cigarettes:
                // One HP back.
                n.AddHp(n.Turn, 1);
                pool.Outcomes.Add((1, n));
                return;

            case Item.Beer:
                // Racks the chambered shell out without firing it. A dealer who knew it was blank doesn't forget that.
                if (n.RealDealer && n.Turn == Side.Dealer && DealerPolicy.KnowsShell(n) && DealerPolicy.DealerChanceLive(n) == 0) n.DealerAimSelf = true;
                Resolve(n, pop: true, pool);
                return;

            case Item.Handsaw:
                // Next shot does double damage.
                n.SawActive = true;
                pool.Outcomes.Add((1, n));
                return;

            case Item.Handcuffs:
                // The other side skips its next turn.
                n.SetCuffed(Other(n.Turn), true);
                pool.Outcomes.Add((1, n));
                return;

            case Item.Inverter:
                // A dealer that knew the shell (it only inverts a known blank) knows it after the swap
                // too, and shoots accordingly. Its next move shows what the shell is, so the player may
                // as well know it here: the shell is fired or racked before the player moves again.
                if (n.Turn == Side.Dealer && n.Known[0] == ShellKnowledge.Unknown && DealerPolicy.KnowsShell(n))
                {
                    bool wasLive = DealerPolicy.DealerChanceLive(n) >= 1;
                    n.Known = pool.Copy(n.Known);
                    // Counts hold the original type (an earlier, unknown inversion is folded in first).
                    if (n.CurrentInverted) n.Recount(wasLive);
                    n.CurrentInverted = false;
                    n.Known[0] = wasLive ? ShellKnowledge.Live : ShellKnowledge.Blank;
                }
                if (n.Turn == Side.Dealer && n.Known[0] != ShellKnowledge.Unknown && DealerPolicy.KnowsShell(n))
                    n.DealerKnowsCurrent = true;
                // Flip the shell: a known type just swaps (on its own copy of Known), an unknown one is marked as flipped.
                if (n.Known[0] != ShellKnowledge.Unknown) n.Known = pool.Copy(n.Known);
                n.FlipCurrent();
                pool.Outcomes.Add((1, n));
                return;

            case Item.ExpiredMedicine:
            {
                // Lets the dealer policy know it just gambled on medicine.
                if (n.Turn == Side.Dealer) n.DealerTookMedicine = true;
                // Two equally likely outcomes: +2 HP, or -1 HP (the game's MedicineManager and
                // DealerIntelligence both flip randf < 0.5, whatever its item text says). Heal first:
                // the Explainer reads them in this order.
                var heal = pool.Copy(n);
                heal.AddHp(heal.Turn, 2);
                n.AddHp(n.Turn, -1);
                pool.Outcomes.Add((0.5, heal));
                pool.Outcomes.Add((0.5, n));
                return;
            }

            case Item.BurnerPhone:
                if (n.Turn == Side.Player)
                {
                    BurnerPhone(n, pool);
                    return;
                }
                // The dealer's call teaches the player nothing, and outside endless mode the dealer
                // doesn't act on it either.
                if (n.RealDealer && n.DoubleOrNothing && n.Remaining > 1 && n.DealerCall != GameState.KnowsAll)
                {
                    // He remembers the call before it too.
                    n.DealerEarlierCall = n.DealerCall;
                    n.DealerCall = n.Remaining - 1;
                    if (n.DealerThought && n.DealerEarlierCall > 0 && !DealerPolicy.KnowsShell(n))
                    {
                        Remember(n, pool, again: true);
                        return;
                    }
                    n.DealerThought = false;
                    n.DealerMissedOnly = false; // the new call can have named it
                }
                pool.Outcomes.Add((1, n));
                return;

            default:
                pool.Outcomes.Add((1, n));
                return;
        }
    }

    /// <summary>Reveals one random shell that isn't chambered.</summary>
    private static void BurnerPhone(GameState n, SearchPool pool)
    {
        // Shells the phone could talk about (everything but the chambered one).
        int others = n.Remaining - 1;
        // Nothing after the current shell: the call says nothing.
        if (others <= 0)
        {
            pool.Outcomes.Add((1, n));
            return;
        }

        // Chance an unknown shell is live.
        n.CountUnknown(out int unknownLive, out int unknownCount);
        double pLive = unknownCount == 0 ? 0 : (double)unknownLive / unknownCount;
        // Each later position is equally likely to be the one revealed, but the game never names the
        // eighth shell: a call about that one names the seventh instead.
        const int Eighth = 7;
        bool full = n.RealDealer && n.Remaining == Eighth + 1;

        for (int pos = 1; pos < (full ? Eighth : n.Remaining); pos++)
        {
            double pPos = (full && pos == Eighth - 1 ? 2.0 : 1.0) / others;
            // Already known: the call tells nothing new.
            if (n.Known[pos] != ShellKnowledge.Unknown)
            {
                pool.Outcomes.Add((pPos, pool.Copy(n)));
                continue;
            }
            // Unknown position: one outcome for live, one for blank.
            for (int i = 0; i < 2; i++)
            {
                bool live = i == 0;
                double p = pPos * (live ? pLive : 1 - pLive);
                if (p <= 0) continue;
                var o = pool.Copy(n);
                var k = pool.Copy(n.Known);
                k[pos] = live ? ShellKnowledge.Live : ShellKnowledge.Blank;
                o.Known = k;
                pool.Outcomes.Add((p, o));
            }
        }
    }
}
