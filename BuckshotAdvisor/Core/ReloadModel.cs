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
    public static double ItemHealth(int[] items, int hp, int maxHp, bool canHeal = true)
    {
        // How much health the side could still heal.
        int room = Math.Max(0, maxHp - hp);
        // Cigarettes beyond that room are only worth a little.
        double cigs = !canHeal ? 0 : Math.Min(items[(int)Item.Cigarettes], room) + 0.2 * Math.Max(0, items[(int)Item.Cigarettes] - room);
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
        // Effective health of each side, after the other side's saws.
        double p = AfterSaws(Lasting(s, Side.Player), s.DealerItems, s.ItemsPerBox);
        double d = AfterSaws(Lasting(s, Side.Dealer), s.PlayerItems, s.ItemsPerBox);
        // Items help but can't take a side below one point or make a win certain.
        var table = s.DoubleOrNothing ? FreshLoadDoubleOrNothing : FreshLoad;
        return Interpolate(table, Math.Clamp(p, 0.5, MaxHp), Math.Clamp(d, 0.5, MaxHp));
    }

    /// <summary>
    /// Effective health once the other side's handsaws are counted. A saw only adds the second point of a
    /// hit, so it can't take more than the health above the last point: against a side on 1 HP any live
    /// round already kills, and the saw adds nothing.
    /// </summary>
    private static double AfterSaws(double health, int[] otherItems, int perBox) =>
        health - Math.Min(ItemDamage(otherItems) + RestockDamage(otherItems, perBox), Math.Max(0, health - 1));

    /// <summary>Bilinear interpolation of a fresh-load table at fractional health.</summary>
    private static double Interpolate(double[,] fresh, double p, double d)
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
            fresh[ph, dh];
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
