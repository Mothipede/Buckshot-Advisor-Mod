namespace BuckshotAdvisor.Core;

/// <summary>Items in the base game (v2). Order matters: it is the index into item count arrays.</summary>
public enum Item
{
    MagnifyingGlass,
    Cigarettes,
    Beer,
    Handsaw,
    Handcuffs,
    BurnerPhone,
    Inverter,
    Adrenaline,
    ExpiredMedicine,
}

/// <summary>The two seats at the table. Also says whose turn it is (<see cref="GameState.Turn"/>).</summary>
public enum Side { Player, Dealer }

/// <summary>What the player knows about one shell still in the shotgun.</summary>
public enum ShellKnowledge : sbyte { Unknown = 0, Live = 1, Blank = 2 }

/// <summary>
/// Everything the player can legitimately see. Deliberately has no field for the real
/// hidden shell order: the advisor only works from public info (shell counts shown at load,
/// shots fired, beer ejects) and the player's own reveals (magnifier, burner phone).
/// </summary>
public sealed class GameState
{
    // One slot per entry in Item, used to size the item arrays.
    public const int ItemKinds = 9;

    /// <summary>Item slots on each side of the table (the game's ItemManager checks for 8).</summary>
    public const int Slots = 8;

    /// <summary>The most of each item a side can hold in double or nothing, in the order of <see cref="Item"/>.</summary>
    internal static readonly int[] DoubleOrNothingLimits = [3, 1, 2, 3, 1, 1, 8, 2, 1];

    /// <summary>Live shells still in the gun, including the chambered one.</summary>
    public int Live { get; set; }
    /// <summary>Blank shells still in the gun, including the chambered one.</summary>
    public int Blank { get; set; }

    /// <summary>Knowledge per remaining shell; index 0 is the chambered shell.</summary>
    public ShellKnowledge[] Known { get; set; }

    /// <summary>
    /// True when an inverter was used on the chambered shell while its type was unknown.
    /// Live/Blank then still count the shell's ORIGINAL type.
    /// </summary>
    public bool CurrentInverted { get; set; }

    // Current health of each side, and the round's starting (max) health.
    public int PlayerHp { get; set; }
    public int DealerHp { get; set; }
    public int MaxHp { get; set; }

    // How many of each item each side holds, indexed by (int)Item.
    public int[] PlayerItems { get; set; }
    public int[] DealerItems { get; set; }

    // Whose move it is.
    public Side Turn { get; set; }
    /// <summary>Handsaw is active for the next shot.</summary>
    public bool SawActive { get; set; }
    // A cuffed side skips its next turn.
    public bool PlayerCuffed { get; set; }
    public bool DealerCuffed { get; set; }

    /// <summary>
    /// The other side has just skipped a turn and still wears the cuffs (they come off at their next
    /// turn), so the side to move can't cuff them again. Cleared when the turn passes.
    /// </summary>
    public bool CuffsOn { get; set; }

    /// <summary>
    /// The dealer has seen the chambered shell this turn (its own magnifying glass). Only used by the
    /// realistic dealer model, which decides from what the dealer knows rather than what the player knows.
    /// </summary>
    public bool DealerKnowsCurrent { get; set; }

    /// <summary>
    /// The dealer has taken Expired Medicine since its last shot. The game's dealer takes at most one
    /// per turn (its own or one stolen with adrenaline), so it won't take another until it has shot.
    /// </summary>
    public bool DealerTookMedicine { get; set; }

    /// <summary>
    /// The match is double or nothing (the game's RoundManager.endless). Its dealer reads the shell
    /// counts instead of flipping a coin: see <see cref="DealerPolicy"/>.
    /// </summary>
    public bool DoubleOrNothing { get; set; }

    /// <summary>
    /// The third round of a double or nothing run. If the player doubles again after it, the game leaves
    /// both sides' items on the table for the next run's first round (after the other rounds it clears them),
    /// so what is left when the dealer dies still counts. The solver then ranks by both rounds.
    /// </summary>
    public bool ItemsCarryOver { get; set; }

    /// <summary>
    /// The final round of a normal match (not double or nothing): when a side drops to 2 HP or less
    /// its defibrillator wire is cut, its health is set to 1 and it can't heal any more (the game's
    /// HealthCounter and RoundManager.wireIsCut_*). In this mode a side at 2 or less is always cut.
    /// </summary>
    public bool SuddenDeath { get; set; }

    /// <summary>
    /// How many items each side took from the box for this load (the game's RoundClass.numberOfItemsToGrab), or 0
    /// when unknown or there was no box. A normal round's next box has as many, one of double or nothing only from
    /// the fifth load on. New items only fit in empty slots: see <see cref="ReloadNormal.ItemsInTheWay"/> and
    /// <see cref="ReloadDon.ItemsInTheWay"/>.
    /// </summary>
    public int ItemsPerBox { get; set; }

    /// <summary>
    /// Both trays in the order the game keeps them, 4 bits an item (<see cref="Item"/> + 1), the first
    /// item lowest. The dealer uses his items in this order (<see cref="DealerPolicy"/>). Always the same
    /// items as the counts: see <see cref="LayTrays"/>.
    /// </summary>
    public uint DealerOrder { get; set; }
    public uint PlayerOrder { get; set; }

    /// <summary>
    /// The dealer racked a blank he knew about with beer, and the game doesn't make him forget it: in
    /// normal mode he takes the next shell for a blank too, in double or nothing he still aims at himself.
    /// </summary>
    public bool DealerAimSelf { get; set; }

    /// <summary>
    /// Double or nothing, where he remembers his phone calls: how many shells his last call could have named,
    /// 0 for no call, <see cref="KnowsAll"/> when he can place every shell left. Shells that have left the gun
    /// since still count, unless he turned out not to know them (<see cref="Rules.Remember(GameState)"/>).
    /// </summary>
    public int DealerCall { get; set; }

    /// <summary>The <see cref="DealerCall"/> of a dealer who can place every shell left.</summary>
    public const int KnowsAll = 8;

    /// <summary>
    /// The same for a call he made earlier in the load, when he made a second one (his own phone and one he
    /// stole): he remembers both. 0 when there is none.
    /// </summary>
    public int DealerEarlierCall { get; set; }

    /// <summary>
    /// He wasn't sure of a shell while only one of the other kind was left, so his calls didn't name that one:
    /// it would have told him the rest.
    /// </summary>
    public bool DealerMissedOnly { get; set; }

    /// <summary>Whether <see cref="Rules.Remember(GameState)"/> already settled what that call tells him about the chambered shell.</summary>
    public bool DealerThought { get; set; }

    /// <summary>
    /// He saw a cigarette pack the last time he went through the items (his, or the player's while he had
    /// adrenaline). He doesn't take medicine while he remembers one.
    /// </summary>
    public bool DealerSawCigs { get; set; }

    /// <summary>Which load of the round this is, from 0. Normal rounds always deal the same loads.</summary>
    public int LoadIndex { get; set; }

    /// <summary>A tray's items packed into one number, for <see cref="PlayerOrder"/> and <see cref="DealerOrder"/>.</summary>
    public static uint Pack(IEnumerable<Item> tray)
    {
        uint order = 0;
        int shift = 0;
        foreach (var item in tray)
        {
            if (shift == 32) break; // a tray holds 8
            order |= (uint)(item + 1) << shift;
            shift += 4;
        }
        return order;
    }

    /// <summary>The items of a packed tray, in order.</summary>
    public static List<Item> Unpack(uint order)
    {
        var tray = new List<Item>();
        for (; order != 0; order >>= 4) tray.Add((Item)((order & 15) - 1));
        return tray;
    }

    /// <summary>
    /// Notes the order of both trays, which decides what the dealer uses first. The counts decide which items
    /// there are: an item in a tray that they don't have is left out, and one that is missing from the tray (all
    /// of them when an older bridge or a hand-written state file gives no order) goes at the end, in
    /// <see cref="AssumedOrder"/>.
    /// </summary>
    public void LayTrays(List<Item>? player, List<Item>? dealer)
    {
        PlayerOrder = Pack(Matching(player, PlayerItems));
        DealerOrder = Pack(Matching(dealer, DealerItems));

        static List<Item> Matching(List<Item>? tray, int[] counts)
        {
            var missing = (int[])counts.Clone();
            var order = new List<Item>();
            foreach (var item in tray ?? [])
                if (Enum.IsDefined(item) && missing[(int)item]-- > 0) order.Add(item);
            foreach (var item in AssumedOrder)
                for (; missing[(int)item] > 0; missing[(int)item]--) order.Add(item);
            return order;
        }
    }

    /// <summary>
    /// The order items are taken to lie in when it isn't known: healing first, then what tells or changes the
    /// shell, then the cuffs, and last the saw and adrenaline.
    /// </summary>
    private static readonly Item[] AssumedOrder =
    [
        Item.Cigarettes, Item.ExpiredMedicine, Item.MagnifyingGlass, Item.Beer, Item.Inverter, Item.BurnerPhone,
        Item.Handcuffs, Item.Handsaw, Item.Adrenaline,
    ];

    // The order without the first copy of the item; the ones after it move up.
    private static uint Without(uint order, Item item)
    {
        for (int shift = 0; shift < 32 && (order >> shift) != 0; shift += 4)
        {
            if (((order >> shift) & 15) != (uint)(item + 1)) continue;
            uint before = order & ((1u << shift) - 1);
            uint after = shift == 28 ? 0 : order >> (shift + 4) << shift;
            return before | after;
        }
        return order;
    }

    /// <summary>Takes a used or stolen item out of its owner's tray order. The counts are the caller's.</summary>
    internal void Spend(Side owner, Item item)
    {
        if (owner == Side.Player) PlayerOrder = Without(PlayerOrder, item);
        else DealerOrder = Without(DealerOrder, item);
    }

    /// <summary>The side's wire is cut: it is on its last point and nothing heals it.</summary>
    public bool CannotHeal(Side s) => SuddenDeath && HpOf(s) <= 2;

    // Shells left in the gun.
    public int Remaining => Live + Blank;

    public GameState()
    {
        // A fresh state: empty gun, empty trays, player to move.
        Known = [];
        PlayerItems = new int[ItemKinds];
        DealerItems = new int[ItemKinds];
        Turn = Side.Player;
    }

    /// <summary>Copies every field and shares the arrays; skips the default arrays the public constructor makes.</summary>
    private GameState(GameState o) => CopyFrom(o);

    /// <summary>
    /// Makes this state equal to another one, sharing its Known and item arrays. For <see cref="SearchPool"/>:
    /// <see cref="Rules"/> gives a child its own copy of an array before changing it (copy on write), so
    /// searching doesn't copy three arrays for every position.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Known), nameof(PlayerItems), nameof(DealerItems))]
    internal void CopyFrom(GameState o)
    {
        Live = o.Live;
        Blank = o.Blank;
        Known = o.Known;
        CurrentInverted = o.CurrentInverted;
        PlayerHp = o.PlayerHp;
        DealerHp = o.DealerHp;
        MaxHp = o.MaxHp;
        PlayerItems = o.PlayerItems;
        DealerItems = o.DealerItems;
        Turn = o.Turn;
        SawActive = o.SawActive;
        PlayerCuffed = o.PlayerCuffed;
        DealerCuffed = o.DealerCuffed;
        CuffsOn = o.CuffsOn;
        DealerKnowsCurrent = o.DealerKnowsCurrent;
        DealerTookMedicine = o.DealerTookMedicine;
        DoubleOrNothing = o.DoubleOrNothing;
        SuddenDeath = o.SuddenDeath;
        ItemsCarryOver = o.ItemsCarryOver;
        ItemsPerBox = o.ItemsPerBox;
        DealerOrder = o.DealerOrder;
        PlayerOrder = o.PlayerOrder;
        DealerAimSelf = o.DealerAimSelf;
        DealerCall = o.DealerCall;
        DealerEarlierCall = o.DealerEarlierCall;
        DealerMissedOnly = o.DealerMissedOnly;
        DealerThought = o.DealerThought;
        DealerSawCigs = o.DealerSawCigs;
        LoadIndex = o.LoadIndex;
    }

    /// <summary>A fully independent copy: the arrays are copied too, so changes never leak back.</summary>
    public GameState Clone() => new(this)
    {
        Known = (ShellKnowledge[])Known.Clone(),
        PlayerItems = (int[])PlayerItems.Clone(),
        DealerItems = (int[])DealerItems.Clone(),
    };

    /// <summary>A fully independent, normalised copy (see <see cref="Normalize"/>); this state is untouched.</summary>
    public GameState Normalized()
    {
        var c = Clone();
        c.Normalize();
        return c;
    }

    /// <summary>
    /// Makes sure Known has one entry per remaining shell, that the trays hold the items the counts say
    /// (<see cref="LayTrays"/>), and that in the final round a side on 2 HP counts as cut (1 HP): the game can
    /// show 2 for a moment before the wire is cut.
    /// </summary>
    public void Normalize()
    {
        // Final round: 2 HP means the wire is cut, so treat it as 1.
        if (SuddenDeath)
        {
            if (PlayerHp == 2) PlayerHp = 1;
            if (DealerHp == 2) DealerHp = 1;
        }
        // Pad or trim Known so it matches the shell count.
        if (Known.Length != Remaining)
        {
            var k = new ShellKnowledge[Remaining];
            Array.Copy(Known, k, Math.Min(Known.Length, k.Length));
            Known = k;
        }
        LayTrays(Unpack(PlayerOrder), Unpack(DealerOrder));
    }

    // Small helpers so callers can ask about either side by Side.
    public int[] ItemsOf(Side s) => s == Side.Player ? PlayerItems : DealerItems;
    public int HpOf(Side s) => s == Side.Player ? PlayerHp : DealerHp;

    public void AddHp(Side s, int delta)
    {
        // Healing does nothing once the wire is cut.
        if (delta > 0 && CannotHeal(s)) return;
        // Health never goes below 0 or above the round's max.
        int hp = Math.Clamp(HpOf(s) + delta, 0, MaxHp);
        if (SuddenDeath && hp is 1 or 2) hp = 1; // the wire is cut
        if (s == Side.Player) PlayerHp = hp; else DealerHp = hp;
    }

    /// <summary>
    /// The chambered shell turned out to be the other type than counted (an inverter): it now counts
    /// as live when <paramref name="asLive"/>, as blank otherwise.
    /// </summary>
    public void Recount(bool asLive)
    {
        if (asLive) { Blank--; Live++; } else { Live--; Blank++; }
    }

    /// <summary>
    /// An inverter on the chambered shell: a known type swaps (Known is changed in place, so the caller
    /// must own it), an unknown one is marked as flipped.
    /// </summary>
    internal void FlipCurrent()
    {
        if (Known[0] == ShellKnowledge.Unknown) { CurrentInverted = !CurrentInverted; return; }
        bool nowLive = Known[0] == ShellKnowledge.Blank;
        Known[0] = nowLive ? ShellKnowledge.Live : ShellKnowledge.Blank;
        Recount(nowLive);
    }

    public bool IsCuffed(Side s) => s == Side.Player ? PlayerCuffed : DealerCuffed;

    public void SetCuffed(Side s, bool v)
    {
        if (s == Side.Player) PlayerCuffed = v; else DealerCuffed = v;
    }

    // How many shells the player already knows are live / blank.
    public int KnownLiveCount() { int c = 0; foreach (var k in Known) if (k == ShellKnowledge.Live) c++; return c; }
    public int KnownBlankCount() { int c = 0; foreach (var k in Known) if (k == ShellKnowledge.Blank) c++; return c; }

    /// <summary>Live and blank shells the player hasn't placed yet, in one pass over Known.</summary>
    internal void CountUnknown(out int unknownLive, out int unknownCount)
    {
        int live = 0, blank = 0;
        foreach (var k in Known)
        {
            if (k == ShellKnowledge.Live) live++;
            else if (k == ShellKnowledge.Blank) blank++;
        }
        unknownLive = Live - live;
        unknownCount = Remaining - live - blank;
    }

    /// <summary>
    /// Chance the chambered shell fires live, given everything the player knows.
    /// </summary>
    public double ChanceCurrentLive()
    {
        // Empty gun: nothing can fire.
        if (Remaining == 0) return 0;
        var k = Known[0];
        // Already known: certain live or certain blank.
        if (k != ShellKnowledge.Unknown) return k == ShellKnowledge.Live ? 1 : 0;
        // Otherwise the chance is unknown live shells / unknown shells.
        CountUnknown(out int unknownLive, out int unknownCount);
        double p = unknownCount == 0 ? 0 : (double)unknownLive / unknownCount;
        // A pending inverter flips the odds.
        return CurrentInverted ? 1 - p : p;
    }

    /// <summary>
    /// Packs the position into 119 bits, for the search to keep its result by. The order of the trays isn't in it:
    /// an item always leaves its tray from the front (<see cref="Without"/>), so within one load the counts
    /// already say which items are left where.
    /// Limits: 15 of each shell type, 8 shells known, HP up to 15, 8 of each item, 15 items a box.
    /// </summary>
    public UInt128 Key()
    {
        // Built in two halves of 64 bits: this runs once per searched position.
        ulong head = (uint)Live << 4 | (uint)Blank;
        for (int i = 0; i < 8; i++) head = head << 2 | (uint)(i < Known.Length ? (int)Known[i] : 0);
        head = head << 12 | (uint)PlayerHp << 8 | (uint)DealerHp << 4 | (uint)MaxHp;
        uint flags = (Turn == Side.Player ? 0u : 1u)
                     | (SawActive ? 2u : 0u)
                     | (PlayerCuffed ? 4u : 0u)
                     | (DealerCuffed ? 8u : 0u)
                     | (CurrentInverted ? 16u : 0u)
                     | (DealerKnowsCurrent ? 32u : 0u)
                     | (CuffsOn ? 64u : 0u)
                     | (DealerTookMedicine ? 128u : 0u)
                     | (DoubleOrNothing ? 256u : 0u)
                     | (SuddenDeath ? 512u : 0u);
        uint tail = flags << 4 | (uint)Math.Min(ItemsPerBox, 15);
        // Nine counts of 0 to 8 as the digits of one number below 9^9.
        uint mine = 0, his = 0;
        for (int i = 0; i < ItemKinds; i++)
        {
            mine = mine * 9 + (uint)PlayerItems[i];
            his = his * 9 + (uint)DealerItems[i];
        }
        // 1 + 36 + 10 + 14 bits, then 29 for each tray. PositionTable uses the top three bits of both halves.
        return new UInt128((ItemsCarryOver ? 1UL << 60 : 0) | head << 24 | DealerMemory() << 14 | tail, (ulong)mine << 32 | his);
    }

    /// <summary>What the dealer remembers in 10 bits, without what can't matter any more this load.</summary>
    private uint DealerMemory()
    {
        // Cigarettes only keep him off medicine, and his calls say nothing new about the last shell.
        bool medicine = DealerItems[(int)Item.ExpiredMedicine] > 0
                        || (DealerItems[(int)Item.Adrenaline] > 0 && PlayerItems[(int)Item.ExpiredMedicine] > 0);
        int call = Remaining == 1 ? 0 : DealerCall;
        // Both calls in 6 bits: an earlier one only goes with a last one of 1 to 7.
        uint calls = call == KnowsAll ? 1u : call == 0 ? 0 : (uint)(call << 3 | (DealerEarlierCall & 7));
        return calls << 4
               | (medicine && DealerSawCigs ? 8u : 0)
               | (call > 0 && DealerMissedOnly ? 4u : 0)
               | (DealerAimSelf ? 2u : 0)
               | (DealerThought ? 1u : 0);
    }
}
