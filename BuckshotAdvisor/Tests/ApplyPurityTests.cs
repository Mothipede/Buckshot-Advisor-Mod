using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>Rules.Apply results may share arrays with the input, so Apply must never write into the input.</summary>
public class ApplyPurityTests
{
    public static IEnumerable<object[]> States()
    {
        foreach (var turn in new[] { "Player", "Dealer" })
        foreach (var known in new[] { "[]", "[\"Live\"]", "[\"Blank\", \"Unknown\", \"Live\"]" })
        foreach (var inverted in new[] { false, true })
            yield return [turn, known, inverted];
    }

    // Applying every move to a state must leave that state exactly as it was.
    [Theory]
    [MemberData(nameof(States))]
    public void ApplyLeavesTheInputUnchanged(string turn, string known, bool inverted)
    {
        string all = string.Join(", ", Enum.GetNames<Item>().Select(n => $"\"{n}\": 1"));
        var s = StateDto.Parse($$"""
        { "live": 3, "blank": 2, "known": {{known}}, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "turn": "{{turn}}",
          "playerItems": { {{all}} }, "dealerItems": { {{all}} } }
        """);
        s.Normalize();
        if (inverted && s.Known[0] == ShellKnowledge.Unknown) s.CurrentInverted = true;

        var moves = Solver.LegalMoves(s).ToList();
        Assert.Contains(moves, m => m.Kind == MoveKind.ShootSelf);
        Assert.Contains(moves, m => m.Kind == MoveKind.ShootOpponent);
        Assert.Contains(moves, m => m.Kind == MoveKind.UseItem);

        foreach (var m in moves)
        {
            var key = s.Key();
            var knownBefore = (ShellKnowledge[])s.Known.Clone();
            var playerBefore = (int[])s.PlayerItems.Clone();
            var dealerBefore = (int[])s.DealerItems.Clone();

            Rules.Apply(s, m);

            Assert.True(key == s.Key(), $"{m} changed the input state");
            Assert.Equal(knownBefore, s.Known);
            Assert.Equal(playerBefore, s.PlayerItems);
            Assert.Equal(dealerBefore, s.DealerItems);
        }
    }
}
