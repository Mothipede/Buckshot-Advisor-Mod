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
    private GameState(GameState o)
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
    }

    // Clone copies the arrays too, so changes never leak back.
    /// <summary>A fully independent copy.</summary>
    public GameState Clone() => new(this)
    {
        Known = (ShellKnowledge[])Known.Clone(),
        PlayerItems = (int[])PlayerItems.Clone(),
        DealerItems = (int[])DealerItems.Clone(),
    };

    /// <summary>
    /// A copy that shares Known and the item arrays with this state. Only for <see cref="Rules"/>, which
    /// gives a child its own copy of an array before changing it (copy on write), so searching doesn't
    /// copy three arrays for every position.
    /// </summary>
    internal GameState ShallowClone() => new(this);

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
        // Plain shifts rather than a helper lambda: this runs once per searched position.
        UInt128 k = (uint)Live;
        k = (k << 4) | (uint)Blank;
        for (int i = 0; i < 8; i++) k = (k << 2) | (uint)(i < Known.Length ? (int)Known[i] : 0);
        k = (k << 4) | (uint)PlayerHp;
        k = (k << 4) | (uint)DealerHp;
        k = (k << 4) | (uint)MaxHp;
        foreach (var n in PlayerItems) k = (k << 4) | (uint)n;
        foreach (var n in DealerItems) k = (k << 4) | (uint)n;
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
        k = (k << 10) | flags;
        k = (k << 4) | (uint)Math.Min(ItemsPerBox, 15);
        return k; // 4+4+16+12+72+10+4 = 122 bits
    }
}
