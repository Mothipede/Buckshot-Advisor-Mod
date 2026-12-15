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
    public const int ItemKinds = 9;

    /// <summary>Live shells still in the gun, including the chambered one.</summary>
    public int Live { get; set; }
    /// <summary>Blank shells still in the gun, including the chambered one.</summary>
    public int Blank { get; set; }

    /// <summary>Knowledge per remaining shell; index 0 is the chambered shell.</summary>
    public ShellKnowledge[] Known { get; set; } = [];

    /// <summary>
    /// True when an inverter was used on the chambered shell while its type was unknown.
    /// Live/Blank then still count the shell's ORIGINAL type.
    /// </summary>
    public bool CurrentInverted { get; set; }

    public int PlayerHp { get; set; }
    public int DealerHp { get; set; }
    public int MaxHp { get; set; }

    public int[] PlayerItems { get; set; } = new int[ItemKinds];
    public int[] DealerItems { get; set; } = new int[ItemKinds];

    public Side Turn { get; set; } = Side.Player;
    /// <summary>Handsaw is active for the next shot.</summary>
    public bool SawActive { get; set; }
    public bool PlayerCuffed { get; set; }
    public bool DealerCuffed { get; set; }

    /// <summary>
    /// The dealer has seen the chambered shell this turn (its own magnifying glass). Only used by the
    /// realistic dealer model, which decides from what the dealer knows rather than what the player knows.
    /// </summary>
    public bool DealerKnowsCurrent { get; set; }

    public int Remaining => Live + Blank;

    public GameState Clone() => new()
    {
        Live = Live,
        Blank = Blank,
        Known = (ShellKnowledge[])Known.Clone(),
        CurrentInverted = CurrentInverted,
        PlayerHp = PlayerHp,
        DealerHp = DealerHp,
        MaxHp = MaxHp,
        PlayerItems = (int[])PlayerItems.Clone(),
        DealerItems = (int[])DealerItems.Clone(),
        Turn = Turn,
        SawActive = SawActive,
        PlayerCuffed = PlayerCuffed,
        DealerCuffed = DealerCuffed,
        DealerKnowsCurrent = DealerKnowsCurrent,
    };

    /// <summary>Makes sure Known has one entry per remaining shell.</summary>
    public void Normalize()
    {
        if (Known.Length != Remaining)
        {
            var k = new ShellKnowledge[Remaining];
            Array.Copy(Known, k, Math.Min(Known.Length, k.Length));
            Known = k;
        }
    }

    public int[] ItemsOf(Side s) => s == Side.Player ? PlayerItems : DealerItems;
    public int HpOf(Side s) => s == Side.Player ? PlayerHp : DealerHp;

    public void AddHp(Side s, int delta)
    {
        if (s == Side.Player) PlayerHp = Math.Clamp(PlayerHp + delta, 0, MaxHp);
        else DealerHp = Math.Clamp(DealerHp + delta, 0, MaxHp);
    }

    public bool IsCuffed(Side s) => s == Side.Player ? PlayerCuffed : DealerCuffed;

    public void SetCuffed(Side s, bool v)
    {
        if (s == Side.Player) PlayerCuffed = v; else DealerCuffed = v;
    }

    public int KnownLiveCount() { int c = 0; foreach (var k in Known) if (k == ShellKnowledge.Live) c++; return c; }
    public int KnownBlankCount() { int c = 0; foreach (var k in Known) if (k == ShellKnowledge.Blank) c++; return c; }

    /// <summary>
    /// Chance the chambered shell fires live, given everything the player knows.
    /// </summary>
    public double ChanceCurrentLive()
    {
        if (Remaining == 0) return 0;
        var k = Known[0];
        if (k != ShellKnowledge.Unknown) return k == ShellKnowledge.Live ? 1 : 0;
        int unknownLive = Live - KnownLiveCount();
        int unknownCount = Remaining - KnownLiveCount() - KnownBlankCount();
        double p = unknownCount == 0 ? 0 : (double)unknownLive / unknownCount;
        return CurrentInverted ? 1 - p : p;
    }

    /// <summary>
    /// Packs the whole state into 128 bits for memoising solver results.
    /// Limits: 15 of each shell type, 8 shells known, HP up to 15, item counts up to 15.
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
                     | (DealerKnowsCurrent ? 32u : 0u);
        k = (k << 6) | flags;
        return k; // 4+4+16+12+72+6 = 114 bits
    }
}
