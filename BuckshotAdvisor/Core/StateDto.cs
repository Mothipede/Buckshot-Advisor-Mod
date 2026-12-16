using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuckshotAdvisor.Core;

/// <summary>
/// The JSON message the in-game bridge will send (and what you can type by hand for testing).
/// Items are a name -> count map, e.g. { "Beer": 2, "Handsaw": 1 }.
/// </summary>
public sealed class StateDto
{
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
    public bool DoubleOrNothing { get; set; }
    public bool SuddenDeath { get; set; }

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true,
    };

    public static GameState Parse(string json) =>
        (JsonSerializer.Deserialize<StateDto>(json, Options) ?? throw new JsonException("empty state")).ToState();

    public GameState ToState()
    {
        if (Live < 0 || Blank < 0) throw new ArgumentException("Shell counts can't be negative.");
        if (MaxHp <= 0) MaxHp = Math.Max(PlayerHp, DealerHp);
        var s = new GameState
        {
            Live = Live, Blank = Blank,
            Known = (Known ?? []).ToArray(),
            CurrentInverted = CurrentInverted,
            PlayerHp = PlayerHp, DealerHp = DealerHp, MaxHp = MaxHp,
            PlayerItems = ToCounts(PlayerItems), DealerItems = ToCounts(DealerItems),
            Turn = Turn, SawActive = SawActive,
            PlayerCuffed = PlayerCuffed, DealerCuffed = DealerCuffed,
            DoubleOrNothing = DoubleOrNothing,
            SuddenDeath = SuddenDeath,
        };
        s.Normalize();
        if (s.KnownLiveCount() > s.Live || s.KnownBlankCount() > s.Blank)
            throw new ArgumentException("More known live/blank shells than the counts allow.");
        return s;
    }

    private static int[] ToCounts(Dictionary<Item, int>? items)
    {
        var counts = new int[GameState.ItemKinds];
        if (items != null)
            foreach (var (item, n) in items) counts[(int)item] = n;
        return counts;
    }
}
