using System.Text.Json;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>Parsing the bridge's newline JSON messages (<see cref="Core.Bridge.BridgeMessage"/>).</summary>
public class BridgeMessageTests
{
    // A load line exactly as the bridge writes it parses.
    [Fact]
    public void ParsesLoadAsSentByTheBridge()
    {
        // Exactly the shape advisor_bridge.gd produces (Godot keeps dictionary insertion order).
        var msg = BridgeJson.Parse("""
            {"type":"load","live":3,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,
             "playerItems":{"Beer":2,"Handsaw":1},"dealerItems":{"Cigarettes":1}}
            """);

        var load = Assert.IsType<LoadMessage>(msg);
        Assert.Equal(3, load.Live);
        Assert.Equal(2, load.Blank);
        Assert.Equal(2, load.PlayerItems[Item.Beer]);
        Assert.Equal(1, load.DealerItems[Item.Cigarettes]);
    }

    // Counts no game could have (a line that didn't come from the game) are turned away before the
    // solver ever sees them.
    [Theory]
    [InlineData("""{"type":"load","live":2000000000,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{}}""")]
    [InlineData("""{"type":"load","live":3,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{"Beer":1000},"dealerItems":{}}""")]
    [InlineData("""{"type":"state","playerHp":4,"dealerHp":99999,"maxHp":4,"playerItems":{},"dealerItems":{},"playerCuffed":false,"dealerCuffed":false,"sawActive":false}""")]
    public void ImpossibleCountsAreBadLines(string line)
    {
        Assert.False(BridgeJson.TryParse(line, out var message, out var error));
        Assert.Null(message);
        Assert.NotNull(error);
    }

    // Just past what the game can have: a ninth shell, a ninth item of a kind, a negative shell or
    // item count, health the solver can't store, a ninth shell in the cheat order, an item number that
    // names no item.
    [Theory]
    [InlineData("""{"type":"load","live":5,"blank":4,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{}}""")]
    [InlineData("""{"type":"load","live":9,"blank":0,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{}}""")]
    [InlineData("""{"type":"load","live":-1,"blank":3,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{}}""")]
    [InlineData("""{"type":"load","live":3,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{"Beer":9},"dealerItems":{}}""")]
    [InlineData("""{"type":"load","live":3,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{"Handsaw":-1}}""")]
    [InlineData("""{"type":"load","live":3,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{},"itemsPerBox":9}""")]
    [InlineData("""{"type":"state","playerHp":16,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{},"playerCuffed":false,"dealerCuffed":false,"sawActive":false}""")]
    [InlineData("""{"type":"shells","order":["Live","Live","Live","Live","Blank","Blank","Blank","Blank","Blank"]}""")]
    [InlineData("""{"type":"load","live":3,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{"99":1},"dealerItems":{}}""")]
    public void CountsPastTheGamesLimitsAreBadLines(string line)
    {
        Assert.False(BridgeJson.TryParse(line, out var message, out var error));
        Assert.Null(message);
        Assert.NotNull(error);
    }

    // The game's own largest table still reads: a full eight-shell load, eight of one item, a full
    // box, and a side shown just below 0 health for a moment.
    [Theory]
    [InlineData("""{"type":"load","live":4,"blank":4,"playerHp":6,"dealerHp":6,"maxHp":6,"playerItems":{"Beer":8},"dealerItems":{},"itemsPerBox":8}""")]
    [InlineData("""{"type":"load","live":8,"blank":0,"playerHp":2,"dealerHp":2,"maxHp":2,"playerItems":{},"dealerItems":{}}""")]
    [InlineData("""{"type":"state","playerHp":-1,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{},"playerCuffed":false,"dealerCuffed":false,"sawActive":false}""")]
    [InlineData("""{"type":"shells","order":["Live","Live","Live","Live","Blank","Blank","Blank","Blank"]}""")]
    public void TheGamesLargestCountsStillParse(string line)
    {
        Assert.True(BridgeJson.TryParse(line, out var message, out var error), error);
        Assert.NotNull(message);
    }

    // "type" can be anywhere in the object.
    [Fact]
    public void TypeFieldDoesNotHaveToComeFirst()
    {
        var msg = BridgeJson.Parse("""{"side":"Dealer","type":"turn"}""");
        Assert.Equal(new TurnMessage(Side.Dealer), msg);
    }

    // Each simple message type writes and reads back the same.
    [Theory]
    [MemberData(nameof(SimpleMessages))]
    public void SimpleMessagesRoundTrip(BridgeMessage original)
    {
        string line = BridgeJson.Serialize(original);
        Assert.DoesNotContain('\n', line);
        Assert.Equal(original, BridgeJson.Parse(line));
    }

    public static TheoryData<BridgeMessage> SimpleMessages() => new()
    {
        new HelloMessage(1, "singleplayer"),
        new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 2),
        new EjectMessage(Side.Dealer, Shell.Blank),
        new EjectMessage(Side.Player, null),
        new RevealMessage(3, Shell.Live, Item.BurnerPhone),
        new InvertMessage(Side.Player),
        new ItemMessage(Side.Player, Item.Adrenaline, Stolen: Item.Handsaw),
        new ItemMessage(Side.Dealer, Item.ExpiredMedicine, Medicine: MedicineResult.Hurt),
        new TurnMessage(Side.Player),
        new PhaseMessage("Waiver"),
        new PhaseMessage("RoundWon", 2),
    };

    // A phase line exactly as the bridge writes it parses.
    [Fact]
    public void ParsesPhaseAsSentByTheBridge()
    {
        var msg = BridgeJson.Parse("""{"type":"phase","phase":"Door"}""");
        Assert.Equal(new PhaseMessage("Door"), msg);
        Assert.Null(((PhaseMessage)msg).Round);
        Assert.Equal("""{"type":"phase","phase":"Loading"}""", BridgeJson.Serialize(new PhaseMessage("Loading")));
    }

    // The round field is written only when there is a round.
    [Fact]
    public void PhaseCarriesItsRoundOnlyWhenItHasOne()
    {
        Assert.Equal(new PhaseMessage("RoundWon", 1), BridgeJson.Parse("""{"type":"phase","phase":"RoundWon","round":1}"""));
        Assert.Equal(new PhaseMessage("Died", 2), BridgeJson.Parse("""{"round":2,"phase":"Died","type":"phase"}"""));
        Assert.Equal("""{"type":"phase","phase":"Revived","round":3}""", BridgeJson.Serialize(new PhaseMessage("Revived", 3)));
    }

    // The DoubleOrNothing phase brings the cash, whether it was doubled, and the achievements.
    [Fact]
    public void DoubleOrNothingCarriesTheCashAndTheAchievements()
    {
        var msg = Assert.IsType<PhaseMessage>(BridgeJson.Parse(
            """{"type":"phase","phase":"DoubleOrNothing","cash":1120000,"doubled":true,"achieved":{"ach7":false,"ach10":true}}"""));
        Assert.Equal(1_120_000, msg.Cash);
        Assert.True(msg.Doubled);
        Assert.False(msg.Has(Achievements.Million1000K));
        Assert.True(msg.Has(Achievements.KnowWhenToQuit));
        Assert.Null(msg.Has(Achievements.Nope)); // Steam didn't answer for it

        Assert.Equal(new PhaseMessage("DoubleOrNothing", Cash: 70_000),
            BridgeJson.Parse("""{"type":"phase","phase":"DoubleOrNothing","cash":70000}"""));
    }

    // The compat message's list of missing scripts and fields parses.
    [Fact]
    public void ParsesWhatTheGameLacks()
    {
        // As advisor_bridge.gd's _compat_line sends it.
        var msg = BridgeJson.Parse("""{"missing":["BurnerPhone.gd","RoundManager.endless"],"type":"compat"}""");
        Assert.Equal(["BurnerPhone.gd", "RoundManager.endless"], Assert.IsType<CompatMessage>(msg).Missing);
    }

    // A phase name from a newer bridge still parses.
    [Fact]
    public void UnknownPhaseNamesStillParse() =>
        Assert.Equal(new PhaseMessage("Bathtub"), BridgeJson.Parse("""{"phase":"Bathtub","type":"phase"}"""));

    // A state message writes and reads back the same.
    [Fact]
    public void StateRoundTrips()
    {
        var original = new StateMessage(3, 1, 4,
            new() { [Item.MagnifyingGlass] = 1 }, new() { [Item.Inverter] = 2 },
            PlayerCuffed: false, DealerCuffed: true, SawActive: true);

        var back = Assert.IsType<StateMessage>(BridgeJson.Parse(BridgeJson.Serialize(original)));

        Assert.Equal((3, 1, 4), (back.PlayerHp, back.DealerHp, back.MaxHp));
        Assert.Equal(original.PlayerItems, back.PlayerItems);
        Assert.Equal(original.DealerItems, back.DealerItems);
        Assert.True(back.DealerCuffed);
        Assert.True(back.SawActive);
    }

    // Written messages carry "type" and camelCase field names, as the bridge uses.
    [Fact]
    public void WritesTheTypeAndCamelCaseNames()
    {
        string line = BridgeJson.Serialize(new ShotMessage(Side.Dealer, Side.Player, Shell.Blank, 0));
        Assert.Equal("""{"type":"shot","shooter":"Dealer","target":"Player","result":"Blank","damage":0}""", line);
    }

    // TryParse says no to bad lines instead of throwing.
    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"type":"teleport"}""")]
    [InlineData("""{"live":3}""")]
    [InlineData("""{"type":"shot","result":"Purple"}""")]
    public void BadLinesAreRejectedWithoutThrowing(string line)
    {
        Assert.False(BridgeJson.TryParse(line, out var msg, out var error));
        Assert.Null(msg);
        Assert.False(string.IsNullOrEmpty(error));
    }

    // Parse throws a JsonException for bad input.
    [Fact]
    public void ParseThrowsJsonExceptionForBadInput() =>
        Assert.ThrowsAny<JsonException>(() => BridgeJson.Parse("""{"type":"turn","side":7.5}"""));
}
