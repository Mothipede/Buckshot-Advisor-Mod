using BuckshotAdvisor.Core;
using Xunit.Abstractions;

namespace BuckshotAdvisor.Tests.Scenarios;

/// <summary>
/// Positions from real games where the player questioned the advice. They only check that the
/// solver gives sane numbers; the printed top moves (see <see cref="Top"/>) are the record to compare
/// when the scoring changes. Unknown details (health, the exact trays) are filled in with a plausible
/// guess, noted on each one.
/// </summary>
public class UserPositions(ITestOutputHelper output)
{
    /// <summary>The positions by name, as the state JSON the CLI reads.</summary>
    public static readonly TheoryData<string, string> Cases = new()
    {
        // 2 live, 2 blank, all unknown. Health assumed full (4 each): the advice wasn't "smoke".
        { "a: 2L/2B, adrenaline vs his magnifier",
          """{ "live": 2, "blank": 2, "playerHp": 4, "dealerHp": 4, "maxHp": 4, "playerItems": { "Adrenaline": 1, "Handcuffs": 1, "Handsaw": 2, "Cigarettes": 1 }, "dealerItems": { "Cigarettes": 1, "Beer": 1, "Handsaw": 1, "MagnifyingGlass": 1, "Adrenaline": 1 } }""" },
        // Follow-up to a: the cuffed shot hit, he smoked back to 4; 1 live, 2 blank left.
        { "b: 1L/2B, shoot yourself?",
          """{ "live": 1, "blank": 2, "playerHp": 4, "dealerHp": 4, "maxHp": 4, "playerItems": { "Adrenaline": 1, "Handsaw": 2, "Cigarettes": 1 }, "dealerItems": { "Beer": 1, "Handsaw": 1, "MagnifyingGlass": 1, "Adrenaline": 1 } }""" },
        // A later 1 live, 1 blank. Trays and health (3 each) are a guess at what was left.
        { "c: 1L/1B, steal cuffs or magnifier",
          """{ "live": 1, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "Adrenaline": 1, "Handsaw": 2 }, "dealerItems": { "Handcuffs": 1, "MagnifyingGlass": 1, "Beer": 1 } }""" },
        // 4 live, 4 blank; the magnifier showed shell 1 live, the burner phone shell 7 (both spent).
        { "d: 4L/4B, first live, cuffs too?",
          """{ "live": 4, "blank": 4, "known": ["Live","Unknown","Unknown","Unknown","Unknown","Unknown","Live","Unknown"], "playerHp": 3, "dealerHp": 4, "maxHp": 4, "playerItems": { "Handsaw": 2, "Cigarettes": 1, "Handcuffs": 1, "ExpiredMedicine": 1 }, "dealerItems": { "Handcuffs": 1, "Adrenaline": 1, "Handsaw": 1, "Inverter": 1, "Cigarettes": 1, "ExpiredMedicine": 1 } }""" },
        // After d: you on 1, he on 4; unknown, then live, then blank. Trays are a guess.
        { "e: 1 HP, take the medicine?",
          """{ "live": 2, "blank": 1, "known": ["Unknown","Live","Blank"], "playerHp": 1, "dealerHp": 4, "maxHp": 4, "playerItems": { "Handsaw": 1, "Handcuffs": 1, "ExpiredMedicine": 1 }, "dealerItems": { "Handcuffs": 1, "Adrenaline": 1, "Handsaw": 1, "Inverter": 1 } }""" },
        { "f1: 3L/2B, saws and cuffs, dealer 4",
          """{ "live": 3, "blank": 2, "playerHp": 3, "dealerHp": 4, "maxHp": 4, "playerItems": { "Handsaw": 2, "Handcuffs": 3 }, "dealerItems": { "Handsaw": 1, "Beer": 2 } }""" },
        { "f2: 3L/2B, saws and cuffs, dealer 2",
          """{ "live": 3, "blank": 2, "playerHp": 3, "dealerHp": 2, "maxHp": 4, "playerItems": { "Handsaw": 2, "Handcuffs": 3 }, "dealerItems": { "Handsaw": 1, "Beer": 2 } }""" },
    };

    /// <summary>The advised moves for a position, best first, as the player sees them.</summary>
    public static List<MoveValue> Advise(string json, int budgetMs, out Solver solver, bool doubleOrNothing = false)
    {
        var state = StateDto.Parse(json);
        state.DoubleOrNothing = doubleOrNothing;
        solver = new Solver();
        return Recommender.Rank(state, solver.Analyze(state.Clone(), budgetMs));
    }

    /// <summary>The top <paramref name="n"/> moves as text lines, e.g. "  62.5 %  Shoot the opponent".</summary>
    public static IEnumerable<string> Top(IEnumerable<MoveValue> ranked, int n = 4) =>
        ranked.Take(n).Select(m => $"  {m.WinChance * 100,5:0.0} %  {Recommender.Describe(m.Move)}");

    // Positions from real games, against the normal dealer: the numbers must be sane.
    [Theory]
    [MemberData(nameof(Cases))]
    public void GivesSaneNumbers(string name, string json) => Check(name, json, doubleOrNothing: false);

    /// <summary>The same positions against double or nothing's count-reading dealer.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void GivesSaneNumbersInDoubleOrNothing(string name, string json) => Check(name, json, doubleOrNothing: true);

    /// <summary>
    /// g: double or nothing, the dealer is cuffed and the player just shot and goes again (the
    /// skipped turn: <see cref="GameState.CuffsOn"/>, no cuffing him again). Advice was "shoot the
    /// dealer"; the player asked about beer first. Shells and health are guesses, so several variants.
    /// The player is at full health in all of them: below it the advice is to smoke first, and the
    /// question is what to do after. The dealer's tray (smoke, cuffs, saw, adrenaline, medicine) is
    /// also a guess at "and more".
    /// </summary>
    public static readonly TheoryData<string, string> CuffedCases = new()
    {
        { "g1: 3L/4B, 4 v 4", CuffedJson(3, 4, 4, 4) },
        { "g2: 3L/4B, 4 v 3", CuffedJson(3, 4, 4, 3) },
        { "g3: 3L/4B, 4 v 2", CuffedJson(3, 4, 4, 2) },
        { "g4: 3L/4B, 4 v 1", CuffedJson(3, 4, 4, 1) },
        { "g5: 2L/3B, 4 v 4", CuffedJson(2, 3, 4, 4) },
        { "g6: 3L/3B, 4 v 4", CuffedJson(3, 3, 4, 4) },
        { "g7: 4L/4B, 4 v 4", CuffedJson(4, 4, 4, 4) },
    };

    private static string CuffedJson(int live, int blank, int playerHp, int dealerHp) =>
        $$"""{ "live": {{live}}, "blank": {{blank}}, "playerHp": {{playerHp}}, "dealerHp": {{dealerHp}}, "maxHp": 4, "playerItems": { "Beer": 2, "Handcuffs": 2, "Cigarettes": 2 }, "dealerItems": { "Cigarettes": 1, "Handcuffs": 1, "Handsaw": 1, "Adrenaline": 1, "ExpiredMedicine": 1 } }""";

    // Dealer cuffed: beer or shoot, compared.
    [Theory]
    [MemberData(nameof(CuffedCases))]
    public void CuffedDealerBeerOrShoot(string name, string json)
    {
        var state = StateDto.Parse(json);
        state.DoubleOrNothing = true;
        state.CuffsOn = true; // his skipped turn is the one just taken: this is the extra shot
        var solver = new Solver();
        var ranked = Recommender.Rank(state, solver.Analyze(state.Clone(), 3000));

        output.WriteLine($"{name} [double or nothing, cuffs on] (depth {solver.DepthReached}{(solver.Exact ? ", exact" : "")})");
        foreach (var line in Top(ranked, 6)) output.WriteLine(line);

        // The beer line, split on what it racks: the best follow-up in each case.
        foreach (var (p, after) in Rules.Apply(state, new Move(MoveKind.UseItem, Item.Beer)))
        {
            var next = new Solver();
            var best = Recommender.Rank(after, next.Analyze(after.Clone(), 3000));
            output.WriteLine($"    beer racks {(after.Live < state.Live ? "live " : "blank")} ({p * 100:0}%):{string.Join(",", Top(best, 2))}");
            Assert.Equal(Side.Player, after.Turn);
            Assert.True(after.CuffsOn);
        }

        Assert.NotEmpty(ranked);
        Assert.All(ranked, m => Assert.InRange(m.WinChance, 0, 1));
    }

    private void Check(string name, string json, bool doubleOrNothing)
    {
        var ranked = Advise(json, 1500, out var solver, doubleOrNothing);

        output.WriteLine($"{name}{(doubleOrNothing ? " [double or nothing]" : "")} (depth {solver.DepthReached}{(solver.Exact ? ", exact" : "")})");
        foreach (var line in Top(ranked)) output.WriteLine(line);

        Assert.NotEmpty(ranked);
        Assert.All(ranked, m => Assert.InRange(m.WinChance, 0, 1));
    }
}
