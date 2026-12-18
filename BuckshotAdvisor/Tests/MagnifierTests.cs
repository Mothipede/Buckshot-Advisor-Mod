using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>
/// From a real game: 1 live, 2 blank, the player holding only a magnifying glass. The advisor used
/// to rate shooting yourself above looking first, only because a glass still in hand at the end of
/// the load earned score. Looking first must never rate below shooting blind.
/// </summary>
public class MagnifierTests
{
    public static TheoryData<int, int> Healths() => new() { { 2, 1 }, { 1, 1 }, { 2, 2 }, { 3, 2 }, { 4, 4 } };

    private static GameState Position(int playerHp, int dealerHp) => StateDto.Parse(
        $$"""{ "live": 1, "blank": 2, "playerHp": {{playerHp}}, "dealerHp": {{dealerHp}}, "maxHp": 4, "playerItems": { "MagnifyingGlass": 1 } }""");

    // Using the magnifier first is never worse than shooting without looking.
    [Theory]
    [MemberData(nameof(Healths))]
    public void LookingFirstIsNeverWorseThanShootingBlind(int playerHp, int dealerHp)
    {
        var moves = new Solver().Analyze(Position(playerHp, dealerHp), timeBudgetMs: 60_000);

        double look = moves.Single(m => m.Move == new Move(MoveKind.UseItem, Item.MagnifyingGlass)).WinChance;
        Assert.Equal(moves[0].WinChance, look, 9);
    }

    // On the last shell of a load, the magnifier and phone gain nothing.
    [Fact]
    public void InformationItemsEarnNothingAtTheEndOfALoad()
    {
        var bare = StateDto.Parse("""{ "live": 0, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4 }""");
        var holding = StateDto.Parse("""{ "live": 0, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "MagnifyingGlass": 2, "BurnerPhone": 1 } }""");

        Assert.Equal(Solver.Heuristic(bare), Solver.Heuristic(holding), 12);
    }

    // Other items keep a little value at the end of a load, for the next one.
    [Fact]
    public void OtherItemsStillCarryALittleValue()
    {
        var bare = StateDto.Parse("""{ "live": 0, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4 }""");
        var holding = StateDto.Parse("""{ "live": 0, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "Handsaw": 1 } }""");

        Assert.True(Solver.Heuristic(holding) > Solver.Heuristic(bare));
    }
}
