using System.Text.Json;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>Parsing the bridge's newline JSON messages (<see cref="Core.Bridge.BridgeMessage"/>).</summary>
public class BridgeMessageTests
{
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

    [Fact]
    public void TypeFieldDoesNotHaveToComeFirst()
    {
        var msg = BridgeJson.Parse("""{"side":"Dealer","type":"turn"}""");
        Assert.Equal(new TurnMessage(Side.Dealer), msg);
    }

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

    [Fact]
    public void ParsesPhaseAsSentByTheBridge()
    {
        var msg = BridgeJson.Parse("""{"type":"phase","phase":"Door"}""");
        Assert.Equal(new PhaseMessage("Door"), msg);
        Assert.Null(((PhaseMessage)msg).Round);
        Assert.Equal("""{"type":"phase","phase":"Loading"}""", BridgeJson.Serialize(new PhaseMessage("Loading")));
    }

    [Fact]
    public void PhaseCarriesItsRoundOnlyWhenItHasOne()
    {
        Assert.Equal(new PhaseMessage("RoundWon", 1), BridgeJson.Parse("""{"type":"phase","phase":"RoundWon","round":1}"""));
        Assert.Equal(new PhaseMessage("Died", 2), BridgeJson.Parse("""{"round":2,"phase":"Died","type":"phase"}"""));
        Assert.Equal("""{"type":"phase","phase":"Revived","round":3}""", BridgeJson.Serialize(new PhaseMessage("Revived", 3)));
    }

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

    [Fact]
    public void PillsCarryHowOftenTheyWereTaken()
    {
        var msg = Assert.IsType<PhaseMessage>(BridgeJson.Parse(
            """{"type":"phase","phase":"Pills","pills":4,"achieved":{"ach3":true,"ach4":false,"ach16":false}}"""));
        Assert.Equal(4, msg.Pills);
        Assert.True(msg.Has(Achievements.ChasingLosses));
        Assert.False(msg.Has(Achievements.HighRollers));
    }

    [Fact]
    public void ParsesWhatTheGameLacks()
    {
        // As advisor_bridge.gd's _compat_line sends it.
        var msg = BridgeJson.Parse("""{"missing":["BurnerPhone.gd","RoundManager.endless"],"type":"compat"}""");
        Assert.Equal(["BurnerPhone.gd", "RoundManager.endless"], Assert.IsType<CompatMessage>(msg).Missing);
    }

    [Fact]
    public void UnknownPhaseNamesStillParse() =>
        Assert.Equal(new PhaseMessage("Bathtub"), BridgeJson.Parse("""{"phase":"Bathtub","type":"phase"}"""));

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

    [Fact]
    public void WritesTheTypeAndCamelCaseNames()
    {
        string line = BridgeJson.Serialize(new ShotMessage(Side.Dealer, Side.Player, Shell.Blank, 0));
        Assert.Equal("""{"type":"shot","shooter":"Dealer","target":"Player","result":"Blank","damage":0}""", line);
    }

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

    [Fact]
    public void ParseThrowsJsonExceptionForBadInput() =>
        Assert.ThrowsAny<JsonException>(() => BridgeJson.Parse("""{"type":"turn","side":7.5}"""));
}
