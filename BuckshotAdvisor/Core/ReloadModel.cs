namespace BuckshotAdvisor.Core;

/// <summary>
/// Scores a position at the end of a load (or past the search horizon) by what usually happens next,
/// instead of a plain health ratio.
///
/// In the game the shotgun is reloaded when it runs empty: cuffs and the saw are cleared, items stay on
/// the table, and the PLAYER always takes the first turn of the new load (the game's StartRound hands
/// control back to the player). So the score is "chance the player wins a fresh game from here, moving
/// first", looked up in a table that is solved once, exactly, for item-less loads:
/// <list type="bullet">
/// <item>each new load has 2 to 8 shells, equally likely, with max(1, n/2) lives (the game's Double or
/// Nothing rule; the campaign uses fixed loads of a similar shape),</item>
/// <item>the player plays perfectly on the counts, the dealer shoots by its own rule (a coin flip on an
/// unknown shell, the obvious shot when the counts settle it; in double or nothing it follows the
/// majority, so that mode has its own table).</item>
/// </list>
/// Items still in hand are then counted as extra health, roughly what each is worth over a load: a
/// cigarette is a point of health, a handsaw is about half a point of damage to the other side, and so on.
/// Those item weights are estimates, not solved values. So are the items still to come: each new load
/// deals <see cref="GameState.ItemsPerBox"/> random items to each side, but only into empty slots of
/// its 8, so a full tray loses them (<see cref="RestockHealth"/>). That is what makes using up a cheap
/// item before a restock worth something. The table is solved for health 0..15, and
/// fractional "effective health" is interpolated.
/// The final round has its own table that also tracks each side's cigarettes (see
/// <see cref="SuddenDeathWinChance"/>): there a cigarette only helps if it is smoked before the wire is cut.
/// </summary>
public static class ReloadModel
{
    // Highest health the fresh-load tables cover.
    public const int MaxHp = 15;

    /// <summary>Item slots on each side of the table (the game's ItemManager checks for 8).</summary>
    public const int Slots = 8;
    // Smallest and largest load the game deals.
    private const int MinShells = 2, MaxShells = 8;

    // Win chances for a fresh load, indexed [player HP, dealer HP].
    private static readonly double[,] FreshLoad = Solve(countReadingDealer: false);
    /// <summary>The same for double or nothing, whose dealer shoots by the counts (see <see cref="DealerPolicy"/>).</summary>
    private static readonly double[,] FreshLoadDoubleOrNothing = Solve(countReadingDealer: true);

    /// <summary>Chance the player wins from a fresh load with these health totals, player first, no items.</summary>
    public static double FreshLoadWinChance(int playerHp, int dealerHp, bool doubleOrNothing = false)
    {
        // Dead sides: certain loss or win.
        if (playerHp <= 0) return 0;
        if (dealerHp <= 0) return 1;
        var table = doubleOrNothing ? FreshLoadDoubleOrNothing : FreshLoad;
        return table[Math.Min(playerHp, MaxHp), Math.Min(dealerHp, MaxHp)];
    }

    /// <summary>
    /// Health-equivalent of the items a side holds. Healing is capped by the room left below max HP.
    /// The magnifying glass and burner phone get nothing: their worth is what they show inside a load,
    /// which the search already counts, and crediting them here made keeping one look better than using it.
    /// Copies of the same item count less and less (see <see cref="Stacked"/>).
    /// </summary>
    public static double ItemHealth(int[] items, int hp, int maxHp, bool canHeal = true, bool countCigarettes = true)
    {
        // How much health the side could still heal.
        int room = Math.Max(0, maxHp - hp);
        // Cigarettes beyond that room are only worth a little. The final round's table counts them
        // itself (countCigarettes false).
        double cigs = !canHeal || !countCigarettes ? 0 : Math.Min(items[(int)Item.Cigarettes], room) + 0.2 * Math.Max(0, items[(int)Item.Cigarettes] - room);
        return cigs
               + (canHeal ? Stacked(items[(int)Item.ExpiredMedicine], 0.4) : 0)
               + Stacked(items[(int)Item.Handcuffs], 0.25)
               + Stacked(items[(int)Item.Beer], 0.2)
               + Stacked(items[(int)Item.Inverter], 0.2)
               + Stacked(items[(int)Item.Adrenaline], 0.25);
    }

    /// <summary>Damage-equivalent of a side's handsaws, taken off the other side's effective health.</summary>
    public static double ItemDamage(int[] items) => Stacked(items[(int)Item.Handsaw], 0.5);

    /// <summary>
    /// Worth of <paramref name="count"/> copies of one item when the first is worth <paramref name="first"/>:
    /// each further copy is worth half the one before. Spare copies get used less: one saw per shot, one
    /// pair of cuffs per opponent turn, and every load deals new items onto an 8-slot table, so a third
    /// pair of cuffs is often still unused when the match ends. Counting copies at full price made
    /// spending one of several look as costly as spending the only one.
    /// </summary>
    public static double Stacked(int count, double first) => first * 2 * (1 - Math.Pow(0.5, count));

    /// <summary>
    /// What the next box is worth to a side, as health: the items it can still fit (free slots, up
    /// to <paramref name="perBox"/>), each a random kind, at what one more of that kind adds to what
    /// it holds (<see cref="ItemHealth"/>, so copies still count less). A full tray gets nothing.
    /// Handsaws are left out here: they count against the other side (<see cref="RestockDamage"/>).
    /// </summary>
    public static double RestockHealth(int[] items, int hp, int maxHp, int perBox, bool canHeal = true)
    {
        // No space on the tray: the box gives nothing.
        int fits = Fits(items, perBox);
        if (fits == 0) return 0;
        int room = Math.Max(0, maxHp - hp);
        // The next cigarette is worth a full point only if there's room to heal it.
        double cig = !canHeal ? 0 : items[(int)Item.Cigarettes] < room ? 1 : 0.2;
        double gain = cig
                      + (canHeal ? Next(items[(int)Item.ExpiredMedicine], 0.4) : 0)
                      + Next(items[(int)Item.Handcuffs], 0.25)
                      + Next(items[(int)Item.Beer], 0.2)
                      + Next(items[(int)Item.Inverter], 0.2)
                      + Next(items[(int)Item.Adrenaline], 0.25);
        // Average over the item kinds, since each item is random.
        return fits * gain / GameState.ItemKinds;
    }

    /// <summary>Like <see cref="RestockHealth"/>, the next box's handsaws: damage to the other side.</summary>
    public static double RestockDamage(int[] items, int perBox) =>
        Fits(items, perBox) * Next(items[(int)Item.Handsaw], 0.5) / GameState.ItemKinds;

    /// <summary>How many of the next box's items fit on a side's tray.</summary>
    public static int Fits(int[] items, int perBox)
    {
        if (perBox <= 0) return 0;
        // Count the items already held.
        int held = 0;
        foreach (var n in items) held += n;
        return Math.Clamp(Slots - held, 0, perBox);
    }

    /// <summary>What one more copy adds when the side already holds <paramref name="count"/> (see <see cref="Stacked"/>).</summary>
    private static double Next(int count, double first) => Stacked(count + 1, first) - Stacked(count, first);

    /// <summary>
    /// Hits a side can take, with its items as health. In sudden death the hit that brings it to 2 or
    /// less leaves it on 1, so it takes one hit fewer than its health; once cut, nothing heals it.
    /// </summary>
    private static double Lasting(GameState s, Side side)
    {
        // hp = current health, items = the side's tray.
        int hp = s.HpOf(side);
        // Normal rounds: health plus items plus the next box.
        var items = s.ItemsOf(side);
        // Wire already cut: only one hit left and no healing.
        if (!s.SuddenDeath) return hp + ItemHealth(items, hp, s.MaxHp) + RestockHealth(items, hp, s.MaxHp, s.ItemsPerBox);
        // Final round, wire not cut yet: one hit fewer than the health shows.
        if (s.CannotHeal(side)) return 1 + ItemHealth(items, hp, s.MaxHp, canHeal: false) + RestockHealth(items, hp, s.MaxHp, s.ItemsPerBox, canHeal: false);
        return hp - 1 + ItemHealth(items, hp, s.MaxHp) + RestockHealth(items, hp, s.MaxHp, s.ItemsPerBox);
    }

    /// <summary>Chance the player wins, scoring held items as health.</summary>
    public static double Evaluate(GameState s)
    {
        if (s.PlayerHp <= 0) return 0;
        if (s.DealerHp <= 0) return 1;
        if (s.SuddenDeath && !s.DoubleOrNothing) return EvaluateSuddenDeath(s);
        // Effective health of each side, after the other side's saws.
        double p = AfterSaws(Lasting(s, Side.Player), s.DealerItems, s.ItemsPerBox);
        double d = AfterSaws(Lasting(s, Side.Dealer), s.PlayerItems, s.ItemsPerBox);
        // Items help but can't take a side below one point or make a win certain.
        var table = s.DoubleOrNothing ? FreshLoadDoubleOrNothing : FreshLoad;
        return Interpolate((ph, dh) => table[ph, dh], Math.Clamp(p, 0.5, MaxHp), Math.Clamp(d, 0.5, MaxHp));
    }

    /// <summary>
    /// The final round's score. Health is counted in hits left, as in <see cref="Lasting"/>, but the
    /// cigarettes are looked up in <see cref="SuddenDeathWinChance"/> instead of being added to it:
    /// a side only smokes on its own turn, the player moves first after the reload, and a hit that
    /// cuts the wire first leaves the cigarettes worthless. Counted as plain health, the dealer's
    /// cigarettes undid a sawn hit that in fact cuts its wire before it gets to smoke.
    /// </summary>
    private static double EvaluateSuddenDeath(GameState s)
    {
        var table = SuddenDeathTable(s.MaxHp);
        double p = AfterSaws(Hits(Side.Player, out int pCigs), s.DealerItems, s.ItemsPerBox);
        double d = AfterSaws(Hits(Side.Dealer, out int dCigs), s.PlayerItems, s.ItemsPerBox);
        return Interpolate((ph, dh) => table[ph, dh, pCigs, dCigs], Math.Clamp(p, 0.5, MaxHp), Math.Clamp(d, 0.5, MaxHp));

        // Hits the side can take, its other items and the next box counted as extra hits.
        double Hits(Side side, out int cigs)
        {
            int hp = s.HpOf(side);
            var items = s.ItemsOf(side);
            bool canHeal = !s.CannotHeal(side);
            // Only the cigarettes there is room to smoke go in the table; spares count a little, as elsewhere.
            int held = canHeal ? items[(int)Item.Cigarettes] : 0;
            int room = Math.Max(0, s.MaxHp - hp);
            cigs = Math.Min(Math.Min(held, room), MaxCigarettes);
            return (canHeal ? hp - 1 : 1) + 0.2 * (held - cigs)
                   + ItemHealth(items, hp, s.MaxHp, canHeal, countCigarettes: false)
                   + RestockHealth(items, hp, s.MaxHp, s.ItemsPerBox, canHeal);
        }
    }

    /// <summary>Most cigarettes per side the final round's table tracks; more count as this many.</summary>
    public const int MaxCigarettes = 4;

    // The final round's tables, one per max health, built the first time each is needed.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<double[,,,]>> SuddenDeathTables = new();

    private static double[,,,] SuddenDeathTable(int maxHp) =>
        SuddenDeathTables.GetOrAdd(Math.Clamp(maxHp, 1, MaxHp), m => new Lazy<double[,,,]>(() => SolveSuddenDeath(m))).Value;

    /// <summary>
    /// Chance the player wins a fresh final-round load, moving first, with these hits left and
    /// cigarettes and no other items. Hits left are the game's health less one while the wire is
    /// intact (the hit to 2 or less cuts it to 1), and 1 once it is cut. A side smokes at the start
    /// of its turn while it has room and its wire is intact; once cut, cigarettes do nothing.
    /// </summary>
    public static double SuddenDeathWinChance(int playerHits, int dealerHits, int playerCigs, int dealerCigs, int maxHp)
    {
        if (playerHits <= 0) return 0;
        if (dealerHits <= 0) return 1;
        return SuddenDeathTable(maxHp)[Math.Min(playerHits, MaxHp), Math.Min(dealerHits, MaxHp),
            Math.Clamp(playerCigs, 0, MaxCigarettes), Math.Clamp(dealerCigs, 0, MaxCigarettes)];
    }

    private static double[,,,] SolveSuddenDeath(int maxHp)
    {
        // Most hits a side can heal up to: its max health less the point the wire cut takes.
        int maxHits = Math.Max(1, maxHp - 1);
        var fresh = new double[MaxHp + 1, MaxHp + 1, MaxCigarettes + 1, MaxCigarettes + 1];
        var memo = new Dictionary<(int, int, int, int, int, int, bool), double>();
        // A load always fires a live and smoking only turns a cigarette into a hit, so hits plus
        // cigarettes always drop over a load: in that order every end-of-load value is known.
        for (int total = 0; total <= 2 * (MaxHp + MaxCigarettes); total++)
        for (int pk = 0; pk <= MaxHp; pk++)
        for (int dk = 0; dk <= MaxHp; dk++)
        for (int pc = 0; pc <= MaxCigarettes; pc++)
        {
            int dc = total - pk - dk - pc;
            if (dc < 0 || dc > MaxCigarettes) continue;
            if (pk == 0) { fresh[pk, dk, pc, dc] = 0; continue; }
            if (dk == 0) { fresh[pk, dk, pc, dc] = 1; continue; }
            double sum = 0;
            for (int n = MinShells; n <= MaxShells; n++)
            {
                int lives = Math.Max(1, n / 2);
                sum += SuddenDeathLoad(lives, n - lives, pk, dk, pc, dc, true, maxHits, fresh, memo);
            }
            fresh[pk, dk, pc, dc] = sum / (MaxShells - MinShells + 1);
        }
        return fresh;
    }

    // Like Load, in hits left, with each side smoking at the start of its turn.
    private static double SuddenDeathLoad(int live, int blank, int pk, int dk, int pc, int dc, bool playerTurn, int maxHits,
                                          double[,,,] fresh, Dictionary<(int, int, int, int, int, int, bool), double> memo)
    {
        if (pk <= 0) return 0;
        if (dk <= 0) return 1;
        // Gun empty: the reload hands the player the first turn of a fresh load.
        if (live + blank == 0) return fresh[pk, dk, pc, dc];
        // The side to move smokes up to its max while its wire is intact (2+ hits left).
        if (playerTurn) while (pc > 0 && pk >= 2 && pk < maxHits) { pk++; pc--; }
        else while (dc > 0 && dk >= 2 && dk < maxHits) { dk++; dc--; }
        var key = (live, blank, pk, dk, pc, dc, playerTurn);
        if (memo.TryGetValue(key, out var v)) return v;

        double p = (double)live / (live + blank);
        double Shot(bool atPlayer)
        {
            double r = 0;
            if (live > 0)
                r += p * SuddenDeathLoad(live - 1, blank, atPlayer ? pk - 1 : pk, atPlayer ? dk : dk - 1, pc, dc, !playerTurn, maxHits, fresh, memo);
            if (blank > 0)
            {
                bool shooterIsTarget = atPlayer == playerTurn;
                r += (1 - p) * SuddenDeathLoad(live, blank - 1, pk, dk, pc, dc, shooterIsTarget ? playerTurn : !playerTurn, maxHits, fresh, memo);
            }
            return r;
        }

        double value;
        if (playerTurn) value = Math.Max(Shot(atPlayer: false), Shot(atPlayer: true));
        else if (p == 1) value = Shot(atPlayer: true);
        else if (p == 0) value = Shot(atPlayer: false);
        else value = 0.5 * Shot(atPlayer: true) + 0.5 * Shot(atPlayer: false);
        memo[key] = value;
        return value;
    }

    /// <summary>
    /// Effective health once the other side's handsaws are counted. A saw only adds the second point of a
    /// hit, so it can't take more than the health above the last point: against a side on 1 HP any live
    /// round already kills, and the saw adds nothing.
    /// </summary>
    private static double AfterSaws(double health, int[] otherItems, int perBox) =>
        health - Math.Min(ItemDamage(otherItems) + RestockDamage(otherItems, perBox), Math.Max(0, health - 1));

    /// <summary>Bilinear interpolation of a fresh-load table at fractional health.</summary>
    private static double Interpolate(Func<int, int, double> fresh, double p, double d)
    {
        // The four whole-number table cells around (p, d)...
        int p0 = (int)Math.Floor(p), d0 = (int)Math.Floor(d);
        int p1 = Math.Min(p0 + 1, MaxHp), d1 = Math.Min(d0 + 1, MaxHp);
        // ...and how far between them we are.
        double fp = p - p0, fd = d - d0;
        double v00 = At(p0, d0), v01 = At(p0, d1), v10 = At(p1, d0), v11 = At(p1, d1);
        return (1 - fp) * ((1 - fd) * v00 + fd * v01) + fp * ((1 - fd) * v10 + fd * v11);

        // At zero health the table's 0/1 endpoints would make half a point of health look decisive;
        // 0.5 effective health is still alive, so treat 0 as "half of 1".
        double At(int ph, int dh) =>
            ph == 0 ? 0.5 * At(1, dh) :
            dh == 0 ? 0.5 + 0.5 * At(ph, 1) :
            fresh(ph, dh);
    }

    private static double[,] Solve(bool countReadingDealer)
    {
        // fresh[player HP, dealer HP] = win chance for the player.
        var fresh = new double[MaxHp + 1, MaxHp + 1];
        // A load always fires at least one live shell, so it always lowers the total health:
        // solving in order of total health means every end-of-load value is already known.
        for (int total = 2; total <= 2 * MaxHp; total++)
        for (int ph = Math.Max(1, total - MaxHp); ph <= Math.Min(MaxHp, total - 1); ph++)
        {
            // Dealer health that goes with this player health.
            int dh = total - ph;
            var memo = new Dictionary<(int, int, int, int, bool), double>();
            double sum = 0;
            // Average over every load size the game can deal.
            for (int n = MinShells; n <= MaxShells; n++)
            {
                // Lives in a load of n shells.
                int lives = Math.Max(1, n / 2);
                sum += Load(lives, n - lives, ph, dh, true, countReadingDealer, fresh, memo);
            }
            fresh[ph, dh] = sum / (MaxShells - MinShells + 1);
        }
        return fresh;
    }

    private static double Load(int live, int blank, int ph, int dh, bool playerTurn, bool countReading,
                               double[,] fresh, Dictionary<(int, int, int, int, bool), double> memo)
    {
        // Someone is dead.
        if (ph <= 0) return 0;
        if (dh <= 0) return 1;
        // Gun empty: the next load starts fresh (already solved).
        if (live + blank == 0) return fresh[ph, dh];
        var key = (live, blank, ph, dh, playerTurn);
        if (memo.TryGetValue(key, out var v)) return v;

        // Chance the next shell is live.
        double p = (double)live / (live + blank);
        // Value of shooting at the player (atPlayer) or the dealer.
        double Shot(bool atPlayer)
        {
            double r = 0;
            // Live: the target loses a point and the turn passes.
            if (live > 0)
                r += p * Load(live - 1, blank, atPlayer ? ph - 1 : ph, atPlayer ? dh : dh - 1, !playerTurn, countReading, fresh, memo);
            if (blank > 0)
            {
                // Blank: the shooter keeps the turn only if they shot themselves.
                bool shooterIsTarget = atPlayer == playerTurn;
                r += (1 - p) * Load(live, blank - 1, ph, dh, shooterIsTarget ? playerTurn : !playerTurn, countReading, fresh, memo);
            }
            return r;
        }

        double value;
        // The player picks the better shot.
        if (playerTurn)
            value = Math.Max(Shot(atPlayer: false), Shot(atPlayer: true));
        // The dealer shoots the player on a sure live (or when lives outnumber blanks in double or nothing)...
        else if (p == 1 || (countReading && live > blank)) value = Shot(atPlayer: true);
        // ...itself on a sure blank (or fewer lives)...
        else if (p == 0 || (countReading && live < blank)) value = Shot(atPlayer: false);
        // ...and otherwise flips a coin.
        else value = 0.5 * Shot(atPlayer: true) + 0.5 * Shot(atPlayer: false);
        memo[key] = value;
        return value;
    }
}
