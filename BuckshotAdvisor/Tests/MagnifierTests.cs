using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>What a magnifying glass is worth: used now, or kept for the next load.</summary>
public class MagnifierTests
{
    // With both on the last point the next shot can end it, so there is nothing to keep the glass for.
    [Fact]
    public void LookingFirstIsNeverWorseThanShootingBlindOnTheLastPoint()
    {
        var moves = new Solver().Analyze(StateDto.Parse(
            """{ "live": 1, "blank": 2, "playerHp": 1, "dealerHp": 1, "maxHp": 4, "playerItems": { "MagnifyingGlass": 1 } }"""), timeBudgetMs: 60_000);

        double look = moves.Single(m => m.Move == new Move(MoveKind.UseItem, Item.MagnifyingGlass)).WinChance;
        Assert.Equal(moves[0].WinChance, look, 9);
    }

    // Items left at the end of a load are worth something in the next one, the glass too.
    [Theory]
    [InlineData(Item.MagnifyingGlass)]
    [InlineData(Item.Handsaw)]
    public void AnItemLeftAtTheEndOfALoadCounts(Item item)
    {
        var bare = StateDto.Parse("""{ "live": 0, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4 }""");
        var holding = StateDto.Parse($$"""{ "live": 0, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "{{item}}": 1 } }""");

        Assert.True(Solver.Heuristic(holding) > Solver.Heuristic(bare));
    }
}
