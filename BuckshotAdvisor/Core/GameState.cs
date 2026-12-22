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
    /// The final round of a normal match (not double or nothing): when a side drops to 2 HP or less
    /// its defibrillator wire is cut, its health is set to 1 and it can't heal any more (the game's
    /// HealthCounter and RoundManager.wireIsCut_*). In this mode a side at 2 or less is always cut.
    /// </summary>
    public bool SuddenDeath { get; set; }

    /// <summary>
    /// How many items each side takes from the box at the next load (the game's
    /// RoundClass.numberOfItemsToGrab for this load, which the next load of the round repeats), or 0
    /// when unknown or there is no box. New items only fit in empty slots: see
    /// <see cref="ReloadModel.RestockHealth"/>.
    /// </summary>
    public int ItemsPerBox { get; set; }

    /// <summary>
    /// The new brain: the dealer follows the game's own item loop (<see cref="DealerPolicy"/>), which needs
    /// the tray orders below, and the end of a load is scored by <see cref="ReloadNormal"/> or
    /// <see cref="ReloadDon"/>. Off (an older bridge), the dealer has one fixed item order and
    /// <see cref="ReloadModel"/> scores the end of a load.
    /// </summary>
    public bool RealDealer { get; set; }

    /// <summary>
    /// Both trays in the order the game keeps them, 4 bits an item (<see cref="Item"/> + 1), the first
    /// item lowest. Only kept with <see cref="RealDealer"/>.
    /// </summary>
    public uint DealerOrder { get; set; }
    public uint PlayerOrder { get; set; }

    /// <summary>
    /// The dealer racked a blank he knew about with beer, and the game doesn't make him forget it: in
    /// normal mode he takes the next shell for a blank too, in double or nothing he still aims at himself.
    /// </summary>
    public bool DealerAimSelf { get; set; }

    /// <summary>
    /// Double or nothing, where he remembers his phone calls: how many of the next shells his last call
    /// could have named, 0 for no call, <see cref="KnowsAll"/> when he can place every shell left.
    /// </summary>
    public int DealerCall { get; set; }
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

    /// <summary>Whether <see cref="Rules.Remember"/> already settled what that call tells him about the chambered shell.</summary>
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
    /// Notes the order of both trays, which decides what the dealer uses first, and turns the new brain
    /// on. An older bridge doesn't send them, or they don't fit the counts: then the old brain answers.
    /// </summary>
    public void LayTrays(List<Item>? player, List<Item>? dealer)
    {
        RealDealer = player != null && dealer != null && Fits(player, PlayerItems) && Fits(dealer, DealerItems);
        PlayerOrder = RealDealer ? Pack(player!) : 0;
        DealerOrder = RealDealer ? Pack(dealer!) : 0;

        static bool Fits(List<Item> tray, int[] counts)
        {
            var seen = new int[ItemKinds];
            foreach (var item in tray)
            {
                if (!Enum.IsDefined(item)) return false;
                seen[(int)item]++;
            }
            return tray.Count <= 8 && seen.AsSpan().SequenceEqual(counts);
        }
    }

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
        if (!RealDealer) return;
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
        ItemsPerBox = o.ItemsPerBox;
        DealerOrder = o.DealerOrder; PlayerOrder = o.PlayerOrder; RealDealer = o.RealDealer;
        DealerAimSelf = o.DealerAimSelf; DealerCall = o.DealerCall; DealerEarlierCall = o.DealerEarlierCall; DealerMissedOnly = o.DealerMissedOnly; DealerThought = o.DealerThought; DealerSawCigs = o.DealerSawCigs; LoadIndex = o.LoadIndex;
    }

    // Clone copies the arrays too, so changes never leak back.
    /// <summary>A fully independent copy.</summary>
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
    /// Makes sure Known has one entry per remaining shell, and that in the final round a side on 2 HP
    /// counts as cut (1 HP): the game can show 2 for a moment before the wire is cut.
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
    /// Packs the whole state into 128 bits for memoising solver results.
    /// Limits: 15 of each shell type, 8 shells known, HP up to 15, item counts up to 15, 15 items a box.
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
        // The last 14 bits.
        ulong tail = flags << 4 | (uint)Math.Min(ItemsPerBox, 15);
        if (RealDealer)
        {
            var (player, dealer, sawCigs, call) = Canonical();
            // Both calls in 6 bits: an earlier one only goes with a last one of 1 to 7.
            uint calls = call == KnowsAll ? 1u : call == 0 ? 0 : (uint)(call << 3 | (DealerEarlierCall & 7));
            uint extra = (call > 0 && DealerMissedOnly ? 8192u : 0) | (uint)DealerItems[(int)Item.Adrenaline] << 9
                         | (sawCigs ? 256u : 0) | calls << 2 | (DealerAimSelf ? 2u : 0) | (DealerThought ? 1u : 0);
            // 36 + 32 + 32 + 14 + 14 = 128 bits
            return new UInt128(head << 28 | player >> 4, (ulong)player << 60 | (ulong)dealer << 28 | (ulong)extra << 14 | tail);
        }
        ulong mine = 0, his = 0;
        foreach (var n in PlayerItems) mine = mine << 4 | (uint)n;
        foreach (var n in DealerItems) his = his << 4 | (uint)n;
        // 36 + 36 + 36 + 14 = 122 bits
        return new UInt128(head << 22 | mine >> 14, mine << 50 | his << 14 | tail);
    }

    /// <summary>
    /// The tray orders with every kind whose place can't change what the dealer does moved to the front in a
    /// fixed order. Holds for the rest of the load, because items only ever leave the trays:
    /// a saw is only used on a known live, when nothing he still wants depends on it; cigarettes only touch
    /// medicine; without beer he uses everything he wants before he shoots, whatever the order (a phone and a
    /// magnifier together excepted: the call can save him the look); with one shell left only healing is ordered.
    /// </summary>
    private (uint Player, uint Dealer, bool SawCigs, int Call) Canonical()
    {
        const int Mag = 1 << (int)Item.MagnifyingGlass, Cig = 1 << (int)Item.Cigarettes, Beer = 1 << (int)Item.Beer, Saw = 1 << (int)Item.Handsaw,
            Cuffs = 1 << (int)Item.Handcuffs, Phone = 1 << (int)Item.BurnerPhone, Inv = 1 << (int)Item.Inverter, Adr = 1 << (int)Item.Adrenaline;
        var D = DealerItems; var P = PlayerItems;
        bool adr = D[(int)Item.Adrenaline] > 0;
        bool med = D[(int)Item.ExpiredMedicine] > 0 || (adr && P[(int)Item.ExpiredMedicine] > 0);
        int dead = Remaining == 1 ? Mag | Beer | Cuffs | Phone : Remaining == 2 ? Phone : 0; // never wanted again this load
        int free = Adr | Saw | dead;
        if (Remaining == 1) free |= Inv;
        if (!med)
        {
            free |= Cig;
            if (D[(int)Item.Beer] == 0 && (D[(int)Item.BurnerPhone] == 0 || D[(int)Item.MagnifyingGlass] == 0 || Remaining <= 2)) free = -1;
        }
        uint d = FreeFirst(DealerOrder, D, free, dropAdrenaline: true);
        uint po = adr ? FreeFirst(PlayerOrder, P, Adr | dead, dropAdrenaline: false) : Sorted(P);
        return (po, d, DealerSawCigs && med, Remaining == 1 ? 0 : DealerCall);
    }

    private static uint FreeFirst(uint order, int[] items, int free, bool dropAdrenaline)
    {
        uint o = 0; int sh = 0;
        for (int i = 0; i < ItemKinds; i++)
            if ((free >> i & 1) != 0 && !(dropAdrenaline && i == (int)Item.Adrenaline))
                for (int k = items[i]; k > 0 && sh < 32; k--, sh += 4) o |= (uint)(i + 1) << sh;
        for (; order != 0 && sh < 32; order >>= 4)
            if ((free >> (int)((order & 15) - 1) & 1) == 0) { o |= (order & 15) << sh; sh += 4; }
        return o;
    }

    // The items by kind instead of by place.
    private static uint Sorted(int[] items)
    {
        uint order = 0;
        int shift = 0;
        for (int i = 0; i < ItemKinds; i++)
            for (int k = 0; k < items[i] && shift < 32; k++, shift += 4) order |= (uint)(i + 1) << shift;
        return order;
    }
}
