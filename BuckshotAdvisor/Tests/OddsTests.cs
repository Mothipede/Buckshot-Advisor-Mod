using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>Chance of a live shell from the counts and what is known (<see cref="Core.Odds"/>).</summary>
public class OddsTests
{
    // Only a sure thing reads as 100% or 0%; nearly sure shows as 99.9% or 0.1%.
    [Theory]
    [InlineData(1.0, "100%")]
    [InlineData(0.0, "0%")]
    [InlineData(0.9996, "99.9%")]
    [InlineData(0.0004, "0.1%")]
    [InlineData(0.7404, "74%")]
    public void OnlyACertaintyReadsAsOne(double p, string shown) => Assert.Equal(shown, Odds.Percent(p));

    // Decimals are kept when asked for.
    [Fact]
    public void KeepsDecimalsWhenAsked() => Assert.Equal("74.0%", Odds.Percent(0.7404, 1));

    // The info view's exact chances: up to 3 decimals, no trailing zeros, near-sure stops at 99.999%.
    [Theory]
    [InlineData(1 / 3.0, "33.333%")]
    [InlineData(0.5, "50%")]
    [InlineData(0.6125, "61.25%")]
    [InlineData(0.9999999, "99.999%")]
    [InlineData(0.0000001, "0.001%")]
    [InlineData(1.0, "100%")]
    public void ExactKeepsUpToThreeDecimals(double p, string shown) => Assert.Equal(shown, Odds.Exact(p));

    // A sure win comes with the reason it's sure.
    [Fact]
    public void SaysWhyASureWinIsSure()
    {
        // Dealer on 1 HP, you on 5, four lives in six: a live reaches him before he can take 5 HP.
        var s = StateDto.Parse("""{ "live": 4, "blank": 2, "playerHp": 5, "dealerHp": 1, "maxHp": 6 }""");
        var solver = new Solver();
        var best = solver.Analyze(s.Clone(), 5000).MaxBy(m => m.WinChance)!;
        Assert.Equal(1, best.WinChance, 9);

        var why = Explainer.ExplainTop(s, [best], 1, solver.DepthReached)[0];
        Assert.Contains(why.Lines, l => l.StartsWith("This can't lose"));
    }
}