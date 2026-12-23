using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuckshotAdvisor.Core.Bridge;

/// <summary>The type of a shell the player actually saw (fired, ejected or revealed).</summary>
public enum Shell { Live, Blank }

/// <summary>Result of Expired Medicine: +2 HP or -1 HP.</summary>
public enum MedicineResult { Healed, Hurt }

/// <summary>
/// One message from the in-game bridge. On the wire each message is one line of JSON whose
/// "type" field says which kind it is, e.g. {"type":"turn","side":"Player"}.
///
/// In fair play the bridge only sends what the player can see on screen, and reveals are always
/// the player's own. The one exception is cheat mode: only after the advisor sends
/// <see cref="CheatMessage"/> with On = true does the bridge send <see cref="ShellsMessage"/> (the
/// real shell order).
/// </summary>
// Each subtype below is tagged with the "type" value it uses on the wire.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(HelloMessage), "hello")]
[JsonDerivedType(typeof(LoadMessage), "load")]
[JsonDerivedType(typeof(AimMessage), "aim")]
[JsonDerivedType(typeof(ShotMessage), "shot")]
[JsonDerivedType(typeof(EjectMessage), "eject")]
[JsonDerivedType(typeof(RevealMessage), "reveal")]
[JsonDerivedType(typeof(InvertMessage), "invert")]
[JsonDerivedType(typeof(ItemMessage), "item")]
[JsonDerivedType(typeof(TurnMessage), "turn")]
[JsonDerivedType(typeof(StateMessage), "state")]
[JsonDerivedType(typeof(PhaseMessage), "phase")]
[JsonDerivedType(typeof(VolumeMessage), "volume")]
[JsonDerivedType(typeof(NameMessage), "name")]
[JsonDerivedType(typeof(PicksMessage), "picks")]
[JsonDerivedType(typeof(CheatMessage), "cheat")]
[JsonDerivedType(typeof(ShellsMessage), "shells")]
[JsonDerivedType(typeof(CompatMessage), "compat")]
[JsonDerivedType(typeof(ReplayMessage), "replay")]
public abstract record BridgeMessage;

/// <summary>
/// Sent once per connection. Mode is "singleplayer", or "unsupported" (menus, multiplayer).
/// Version is the bridge's protocol version (3: phases carry the round; 4: the cheat switch;
/// 5: "volume"; 6: "compat" and loads that replace the shells left; 7: "replay"; 8: the cash on
/// "DoubleOrNothing"; 9: the achievements a phase can earn; 10: those on "Door" and "Table" too;
/// 11: the items used and the achievements on a turn; 12: the order of the trays and which load it
/// is; 13: whether the items carry over; 14: "aim", the "PillsTaken" and "Heaven" phases), PROTOCOL_VERSION in advisor_bridge.gd.
/// </summary>
public sealed record HelloMessage(int Version, string Mode) : BridgeMessage;

/// <summary>
/// Where the player is, sent when it changes and again after a reconnect. The intro: "Splash"
/// (the game's opening logo, before the menu), "Menu", "Door" ("Pills" while double or nothing can be
/// picked, "PillsTaken" for the two seconds after a yes; "Revived" after dying), "Hallway" (through the restroom door, before the backroom door),
/// "Seat" (walking to the table), "WaiverOffered" (the waiver on the table, to pick up), "Waiver" (picked
/// up, the name machine; "God" while the typed name is GOD), "Rounds" (the health counter shows the round,
/// then the health), "Items" ("ItemsFull" once the player's item slots are all taken with items still in
/// the box), "Charges" (the counter boots up after the box), then, after the load message, "Loading" (the
/// dealer loads the shells shown) and "Table" (the shotgun is back for the player's turn). The match:
/// "Table", "Reload" (the gun ran dry), "Rounds", "Charges", "Items", "Loading", "FinalRound",
/// "ClearingTable" (the last round's items swept off before the box), "RoundWon", "Died", "Lost", "Heaven" (at the gates, after "Lost" in the last round), "Won",
/// "DoubleOrNothing", "CashOut", "Savor" (the camera on the cash), "Ending".
/// Round is the round on the game's indicator (1-3), only for phases that name one
/// ("RoundWon", "Died", "Revived"). Not part of the load replay, and it also comes after an
/// "unsupported" hello (the main menu). Names this version doesn't know are ignored.
/// "DoubleOrNothing" also carries Cash, what cashing out now would pay (protocol 8), and Doubled,
/// whether the player went again and won at least once (protocol 9). "Pills" carries Pills, how
/// many times the double or nothing pills have been taken over all runs (protocol 9).
/// "Pills", "Hallway", "Waiver" and "DoubleOrNothing" carry Achieved (protocol 9; "Door" and
/// "Table" too from protocol 10): for the game's Steam achievement ids that can be earned there
/// ("ach3", see <see cref="Achievements"/>), whether the player has it, only for those Steam
/// answered. At "Table" only those the turn's note could point at are asked about. The bridge sends
/// the phase again when one of them unlocks while the player is still there ("Door", "Pills",
/// "Hallway", "Waiver"); one the player has is never taken back.
/// </summary>
public sealed record PhaseMessage(
    string Phase, int? Round = null, long? Cash = null, bool? Doubled = null, int? Pills = null,
    IReadOnlyDictionary<string, bool>? Achieved = null) : BridgeMessage
{
    /// <summary>Whether Steam says the player has this achievement; null when it didn't answer.</summary>
    public bool? Has(string id) => Achieved != null && Achieved.TryGetValue(id, out bool has) ? has : null;
}

/// <summary>
/// The name on the waiver machine so far, as the player types it (up to
/// <see cref="Overlay.AdviceText.WaiverNameSlots"/> letters), sent when it changes while the machine
/// is up, then "" once it is put away. Like the phase, not part of the load replay.
/// </summary>
public sealed record NameMessage(string Name) : BridgeMessage;

/// <summary>Items taken from the box so far, "1/4", or "" once the box is put away.</summary>
public sealed record PicksMessage(string Picks) : BridgeMessage;

/// <summary>
/// The shotgun was loaded. Live/Blank are the counts the game shows the player before the shells
/// go in. Includes a full snapshot so the tracker starts every load from a clean slate.
/// ItemsPerBox is how many items each side took from the box for this load (0 when there was no
/// box; missing from bridges before protocol 4), which the next load of the round repeats.
/// LoadIndex is which load of the round this is, from 0. PlayerTray/DealerTray are the items in the
/// order the game keeps them, which the dealer goes through his by (all three from protocol 12).
/// </summary>
public sealed record LoadMessage(
    int Live, int Blank,
    int PlayerHp, int DealerHp, int MaxHp,
    Dictionary<Item, int> PlayerItems, Dictionary<Item, int> DealerItems,
    int? ItemsPerBox = null, int? LoadIndex = null,
    List<Item>? PlayerTray = null, List<Item>? DealerTray = null) : BridgeMessage;

/// <summary>
/// The player chose to shoot themselves (Target is always Player): the gun is coming up, and the
/// shot goes off about two seconds later, with its own <see cref="ShotMessage"/>. Says nothing about
/// the shell. Not part of the load replay. From protocol 14.
/// </summary>
public sealed record AimMessage(Side Target) : BridgeMessage;

/// <summary>A shot was fired. Result is what fired (after any inverter). Damage is 0 for a blank.</summary>
public sealed record ShotMessage(Side Shooter, Side Target, Shell Result, int Damage) : BridgeMessage;

/// <summary>
/// A Beer racked the chambered shell out. Result is the colour of the ejected shell, or null if the
/// bridge could not see it (the tracker then knows it has lost count until the next load).
/// </summary>
public sealed record EjectMessage(Side By, Shell? Result) : BridgeMessage;

/// <summary>
/// The player's own Magnifying Glass (position 0, the chambered shell) or Burner Phone
/// (position 1 or later). Never the dealer's.
/// </summary>
public sealed record RevealMessage(int Position, Shell Shell, Item Source) : BridgeMessage;

/// <summary>An Inverter flipped the chambered shell.</summary>
public sealed record InvertMessage(Side By) : BridgeMessage;

/// <summary>
/// Someone used an item. For Adrenaline, Stolen is the item taken from the other side.
/// Medicine is filled in for Expired Medicine when the bridge saw the outcome.
/// Informational: HP and inventories come from <see cref="StateMessage"/>.
/// </summary>
public sealed record ItemMessage(Side By, Item Item, Item? Stolen = null, MedicineResult? Medicine = null) : BridgeMessage
{
    /// <summary>The item whose effect happens: the stolen one for an adrenaline steal.</summary>
    [JsonIgnore] public Item Used => Item == Item.Adrenaline && Stolen is { } stolen ? stolen : Item;
}

/// <summary>
/// It is now this side's turn to act. <paramref name="UsedThisTurn"/>: how many items the game has
/// counted as used by the player this turn (RoundManager.playerCurrentTurnItemArray), 0 once it
/// has started a new turn; null from a bridge before protocol 11, or when the game has no such count.
/// <paramref name="Achieved"/> (protocol 11): what Steam says about the achievements earned with the
/// shotgun, as on the "Table" phase (see <see cref="PhaseMessage"/>), so the turn's advice has them.
/// </summary>
public sealed record TurnMessage(Side Side, int? UsedThisTurn = null,
    IReadOnlyDictionary<string, bool>? Achieved = null) : BridgeMessage;

/// <summary>
/// Snapshot of the public table state (sent whenever it changes). PlayerCuffed / DealerCuffed mean
/// "will skip their next turn", which is how <see cref="Rules"/> models handcuffs. PlayerCuffsOn /
/// DealerCuffsOn are the game's own flags: the cuffs are on, skipped turn or not (no cuffing them again).
/// DoubleOrNothing is the game's RoundManager.endless, whose dealer plays by the shell counts.
/// ItemsCarryOver (protocol 13): see <see cref="GameState.ItemsCarryOver"/>.
/// </summary>
public sealed record StateMessage(
    int PlayerHp, int DealerHp, int MaxHp,
    Dictionary<Item, int> PlayerItems, Dictionary<Item, int> DealerItems,
    bool PlayerCuffed, bool DealerCuffed, bool SawActive,
    bool PlayerCuffsOn = false, bool DealerCuffsOn = false, bool DoubleOrNothing = false,
    bool SuddenDeath = false,
    List<Item>? PlayerTray = null, List<Item>? DealerTray = null, bool ItemsCarryOver = false) : BridgeMessage;

/// <summary>
/// The only message that goes the other way, from the advisor to the bridge: cheat mode was switched
/// on or off. The bridge forgets it on every new connection (it starts fair), so the advisor sends it
/// again after each hello while cheat mode is on.
/// </summary>
public sealed record CheatMessage(bool On) : BridgeMessage;

/// <summary>
/// Cheat mode only: the shells still in the gun as they really are, chambered shell first (the
/// game's ShellSpawner.sequenceArray). Sent right after the advisor switches cheat mode on, and
/// again whenever the order changes (a load, a shell leaving, an inverter).
/// </summary>
public sealed record ShellsMessage(List<Shell> Order) : BridgeMessage;

/// <summary>
/// The game's own volume, 0 (muted) to 1 (full), from its master audio bus. Sent when the bridge
/// connects, whenever the player changes it and every 10 seconds anyway, so the overlay's sounds
/// follow the game's volume (advisor_bridge.gd's _watch_volume). From protocol 5.
/// </summary>
public sealed record VolumeMessage(double Level) : BridgeMessage;

/// <summary>
/// What the game lacks of the scripts and fields the bridge reads (advisor_bridge.gd's
/// REQUIRED_SCRIPTS and REQUIRED_FIELDS), e.g. "BurnerPhone.gd" or "RoundManager.health_player":
/// a game update renamed or removed them, so the advice may be off or missing. Sent only when
/// something is missing, again with the longer list whenever more is found, and on every new
/// connection. From protocol 6.
/// </summary>
public sealed record CompatMessage(List<string> Missing) : BridgeMessage;

/// <summary>
/// The next <see cref="Count"/> messages are the bridge's replay of the load so far, re-sent on a new
/// connection so the advisor can catch up (advisor_bridge.gd's _since_load). The advisor applies them
/// to its picture of the table, but doesn't flash, show or count them again. From protocol 7.
/// </summary>
public sealed record ReplayMessage(int Count) : BridgeMessage;

/// <summary>Reads and writes bridge messages as single JSON lines.</summary>
public static class BridgeJson
{
    // JSON settings shared by reading and writing.
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        // The bridge builds its JSON from Godot dictionaries; don't insist that "type" comes first.
        AllowOutOfOrderMetadataProperties = true,
        // Leave out fields that are null, to keep lines short.
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>One message as one line of JSON (no newline at the end).</summary>
    public static string Serialize(BridgeMessage message) =>
        JsonSerializer.Serialize(message, Options);

    /// <summary>Parses one line. Throws <see cref="JsonException"/> if it isn't a valid message.</summary>
    public static BridgeMessage Parse(string line)
    {
        var message = JsonSerializer.Deserialize<BridgeMessage>(line, Options)
            ?? throw new JsonException("Empty message.");
        CheckRanges(message);
        return message;
    }

    // The most shells the shotgun holds, and the most items a side's eight table slots (or one box)
    // can hold: the game never sends more, and GameState.Key only records the first 8 known shells.
    private const int MaxShells = 8, MaxItems = 8;

    // Health is capped at what GameState.Key can pack (4 bits, as in StateDto and ReloadModel), far
    // above the game's 2 to 6. A small negative is still let through, as before: the game may hold a
    // side below 0 for a moment after a sawn-off shot, and a side at 0 or less is never solved.
    private const int MaxHp = 15;

    /// <summary>
    /// Throws <see cref="JsonException"/> for shell, HP or item counts no game could have, before they
    /// reach the solver: more than the shotgun or a side's slots hold, a negative shell or item count,
    /// an item number that names no item, or health beyond what the solver can store.
    /// </summary>
    private static void CheckRanges(BridgeMessage message)
    {
        switch (message)
        {
            case LoadMessage m:
                Check(0, MaxShells, m.Live, m.Blank, m.Live + m.Blank);
                Check(-MaxHp, MaxHp, m.PlayerHp, m.DealerHp, m.MaxHp);
                Check(0, MaxItems, m.ItemsPerBox ?? 0);
                Check(0, int.MaxValue, m.LoadIndex ?? 0);
                CheckItems(m.PlayerItems, m.DealerItems);
                CheckTrays(m.PlayerTray, m.DealerTray);
                break;
            case StateMessage m:
                Check(-MaxHp, MaxHp, m.PlayerHp, m.DealerHp, m.MaxHp);
                CheckItems(m.PlayerItems, m.DealerItems);
                CheckTrays(m.PlayerTray, m.DealerTray);
                break;
            case ShellsMessage m: if (m.Order == null || m.Order.Count > MaxShells) throw new JsonException("Too many shells."); break;
        }
    }

    private static void Check(int min, int max, params int[] values)
    {
        foreach (int v in values)
            if (v < min || v > max) throw new JsonException($"A count out of range: {v}.");
    }

    private static void CheckItems(params Dictionary<Item, int>?[] sides)
    {
        foreach (var side in sides)
            if (side != null)
                foreach (var (item, count) in side)
                {
                    // A number for a name ("99") reads as an item that doesn't exist.
                    if (!Enum.IsDefined(item)) throw new JsonException($"An unknown item: {(int)item}.");
                    Check(0, MaxItems, count);
                }
    }

    private static void CheckTrays(params List<Item>?[] trays)
    {
        foreach (var tray in trays)
            if (tray != null && (tray.Count > MaxItems || tray.Any(i => !Enum.IsDefined(i)))) throw new JsonException("A tray the game can't have.");
    }

    /// <summary>Like <see cref="Parse"/>, but returns false (with the reason) instead of throwing.</summary>
    public static bool TryParse(string line, out BridgeMessage? message, out string? error)
    {
        try
        {
            message = Parse(line);
            error = null;
            return true;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            message = null;
            error = e.Message;
            return false;
        }
    }
}
