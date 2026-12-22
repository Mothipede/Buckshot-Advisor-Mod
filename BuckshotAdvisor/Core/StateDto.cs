using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuckshotAdvisor.Core;

/// <summary>
/// A position as JSON: the state files you can type by hand, and the table in a bug report.
/// Items are a name -> count map, e.g. { "Beer": 2, "Handsaw": 1 }.
/// </summary>
public sealed class StateDto
{
    // Same fields as GameState, in a shape that's easy to write as JSON.
    public int Live { get; set; }
    public int Blank { get; set; }
    public List<ShellKnowledge>? Known { get; set; }
    public bool CurrentInverted { get; set; }
    public int PlayerHp { get; set; }
    public int DealerHp { get; set; }
    public int MaxHp { get; set; }
    public Dictionary<Item, int>? PlayerItems { get; set; }
    public Dictionary<Item, int>? DealerItems { get; set; }
    public Side Turn { get; set; } = Side.Player;
    public bool SawActive { get; set; }
    public bool PlayerCuffed { get; set; }
    public bool DealerCuffed { get; set; }
    /// <summary>The side that skipped its turn still wears the cuffs, so it can't be cuffed again yet. See <see cref="GameState.CuffsOn"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool CuffsOn { get; set; }
    public bool DoubleOrNothing { get; set; }
    public bool SuddenDeath { get; set; }
    /// <summary>See <see cref="GameState.ItemsCarryOver"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ItemsCarryOver { get; set; }
    /// <summary>Items each side takes from the next box (0: unknown or none). See <see cref="GameState.ItemsPerBox"/>.</summary>
    public int ItemsPerBox { get; set; }

    // The new brain's extras (see the GameState members of the same names). Left out for the old one.
    /// <summary>Both trays in the order the game keeps them; giving both turns the new brain on.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Item>? PlayerTray { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Item>? DealerTray { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int LoadIndex { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int DealerCall { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int DealerEarlierCall { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool DealerSawCigs { get; set; }

    // JSON settings: camelCase names, any letter case accepted, enums as their names.
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true,
    };

    /// <summary>
    /// The position as a state file: what <see cref="Parse"/> reads back, so a reported table can be
    /// rated again with `BuckshotAdvisor state.json`. Items list only what each side holds.
    /// </summary>
    public static StateDto From(GameState s) => new()
    {
        Live = s.Live, Blank = s.Blank,
        Known = [.. s.Known],
        CurrentInverted = s.CurrentInverted,
        PlayerHp = s.PlayerHp, DealerHp = s.DealerHp, MaxHp = s.MaxHp,
        PlayerItems = Held(s.PlayerItems), DealerItems = Held(s.DealerItems),
        Turn = s.Turn, SawActive = s.SawActive,
        PlayerCuffed = s.PlayerCuffed, DealerCuffed = s.DealerCuffed, CuffsOn = s.CuffsOn,
        DoubleOrNothing = s.DoubleOrNothing,
        SuddenDeath = s.SuddenDeath, ItemsCarryOver = s.ItemsCarryOver,
        ItemsPerBox = s.ItemsPerBox,
        PlayerTray = s.RealDealer ? GameState.Unpack(s.PlayerOrder) : null,
        DealerTray = s.RealDealer ? GameState.Unpack(s.DealerOrder) : null,
        LoadIndex = s.LoadIndex, DealerCall = s.DealerCall, DealerEarlierCall = s.DealerEarlierCall, DealerSawCigs = s.DealerSawCigs,
    };

    // A count array as an item -> count map, without the items at 0.
    private static Dictionary<Item, int> Held(int[] counts)
    {
        var held = new Dictionary<Item, int>();
        for (int i = 0; i < counts.Length; i++)
            if (counts[i] > 0) held[(Item)i] = counts[i];
        return held;
    }

    // Reads a JSON string straight into a GameState.
    public static GameState Parse(string json) =>
        (JsonSerializer.Deserialize<StateDto>(json, Options) ?? throw new JsonException("empty state")).ToState();

    public GameState ToState()
    {
        // Reject what the game can't produce. Beyond these limits the solver's packed position key
        // (GameState.Key: 4 bits per count) would mix positions up, so a bad file gets a clear error.
        if (Live < 0 || Blank < 0) throw new ArgumentException("Shell counts can't be negative.");
        if (Live + Blank > 8) throw new ArgumentException("The shotgun holds at most 8 shells.");
        if (PlayerHp < 0 || DealerHp < 0) throw new ArgumentException("Health can't be negative.");
        // No max health given: use the higher of the two.
        if (MaxHp <= 0) MaxHp = Math.Max(PlayerHp, DealerHp);
        if (MaxHp > 15) throw new ArgumentException("Max health above 15 isn't supported.");
        if (PlayerHp > MaxHp || DealerHp > MaxHp) throw new ArgumentException("Health can't be above max health.");
        if (!Enum.IsDefined(Turn)) throw new ArgumentException("Turn must be Player or Dealer.");
        if (Known != null && Known.Any(k => !Enum.IsDefined(k))) throw new ArgumentException("Unknown shell knowledge value.");
        // Check every item count on both trays.
        foreach (var items in new[] { PlayerItems, DealerItems })
            if (items != null)
                foreach (var (item, n) in items)
                {
                    if (!Enum.IsDefined(item)) throw new ArgumentException($"Unknown item {(int)item}.");
                    if (n < 0 || n > 8) throw new ArgumentException($"Item count for {item} must be 0 to 8.");
                }
        if (LoadIndex < 0 || DealerCall is < 0 or > GameState.KnowsAll || DealerEarlierCall is < 0 or >= GameState.KnowsAll)
            throw new ArgumentException("Load or call number the game can't have.");
        // Copy everything into a real GameState.
        var s = new GameState
        {
            Live = Live, Blank = Blank,
            Known = (Known ?? []).ToArray(),
            CurrentInverted = CurrentInverted,
            PlayerHp = PlayerHp, DealerHp = DealerHp, MaxHp = MaxHp,
            PlayerItems = ToCounts(PlayerItems), DealerItems = ToCounts(DealerItems),
            Turn = Turn, SawActive = SawActive,
            PlayerCuffed = PlayerCuffed, DealerCuffed = DealerCuffed, CuffsOn = CuffsOn,
            DoubleOrNothing = DoubleOrNothing,
            SuddenDeath = SuddenDeath, ItemsCarryOver = ItemsCarryOver,
            ItemsPerBox = ItemsPerBox,
            LoadIndex = LoadIndex, DealerCall = DealerCall, DealerEarlierCall = DealerEarlierCall, DealerSawCigs = DealerSawCigs,
        };
        s.LayTrays(PlayerTray, DealerTray);
        // Pad Known to the shell count and fix final-round health.
        s.Normalize();
        if (s.KnownLiveCount() > s.Live || s.KnownBlankCount() > s.Blank)
            throw new ArgumentException("More known live/blank shells than the counts allow.");
        return s;
    }

    // An item -> count map as a count array (also used for the bridge's trays).
    internal static int[] ToCounts(Dictionary<Item, int>? items)
    {
        // One slot per item kind, 0 for anything missing from the map.
        var counts = new int[GameState.ItemKinds];
        if (items != null)
            foreach (var (item, n) in items) counts[(int)item] = n;
        return counts;
    }
}
