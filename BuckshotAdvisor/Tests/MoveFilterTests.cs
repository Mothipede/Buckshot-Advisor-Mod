using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>Moves the search can skip because they never help (<see cref="Core.MoveFilter"/>).</summary>
public class MoveFilterTests
{
    private static GameState Parse(string json) => StateDto.Parse(json);

    // Cuffs and beer are skipped on the last shell.
    [Fact]
    public void NoCuffsOrBeerOnTheLastShell()
    {
        var s = Parse("""{ "live": 1, "blank": 0, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "playerItems": { "Handcuffs": 1, "Beer": 1 } }""");
        var moves = Solver.LegalMoves(s).ToList();
        Assert.DoesNotContain(moves, m => m.WithCuffs);
        Assert.DoesNotContain(moves, m => m.Item == Item.Beer);
        // A known live as the last shell goes at the opponent.
        Assert.DoesNotContain(moves, m => m.Kind == MoveKind.ShootSelf);
    }

    // A last shell known to be blank is only shot at yourself.
    [Fact]
    public void LastBlankIsOnlyShotAtYourself()
    {
        var s = Parse("""{ "live": 0, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "playerItems": { "Handsaw": 1 } }""");
        Assert.Equal([new Move(MoveKind.ShootSelf)], Solver.LegalMoves(s).ToList());
    }

    // No cuffs before shooting yourself with a known blank, since you keep the turn anyway.
    [Fact]
    public void NoCuffsWithAKnownBlankAtYourself()
    {
        var s = Parse("""{ "live": 1, "blank": 1, "known": ["Blank"], "playerHp": 3, "dealerHp": 3, "maxHp": 3, "playerItems": { "Handcuffs": 1 } }""");
        var moves = Solver.LegalMoves(s).ToList();
        Assert.DoesNotContain(moves, m => m.Kind == MoveKind.ShootSelf && m.WithCuffs);
        Assert.Contains(moves, m => m.Kind == MoveKind.ShootOpponent && m.WithCuffs);
    }

    // Before a shot that surely wins, no other item is used.
    [Fact]
    public void NothingRidesAlongASureKill()
    {
        var s = Parse("""{ "live": 2, "blank": 1, "known": ["Live"], "playerHp": 3, "dealerHp": 1, "maxHp": 3, "playerItems": { "Handcuffs": 1, "Handsaw": 1 }, "dealerItems": { "Adrenaline": 1 } }""");
        var moves = Solver.LegalMoves(s).ToList();
        Assert.Contains(new Move(MoveKind.ShootOpponent), moves);
        Assert.DoesNotContain(moves, m => m.Kind == MoveKind.ShootOpponent && (m.WithCuffs || m.WithSaw));
    }

    // The saw stays in the options when the kill needs double damage.
    [Fact]
    public void SawKeptForAKillThatNeedsIt()
    {
        var s = Parse("""{ "live": 2, "blank": 1, "known": ["Live"], "playerHp": 3, "dealerHp": 2, "maxHp": 3, "playerItems": { "Handcuffs": 1, "Handsaw": 1 } }""");
        var moves = Solver.LegalMoves(s).ToList();
        Assert.Contains(new Move(MoveKind.ShootOpponent, WithSaw: true), moves);
        // Cuffs only alongside the shot that doesn't kill.
        Assert.Contains(new Move(MoveKind.ShootOpponent, WithCuffs: true), moves);
        Assert.DoesNotContain(new Move(MoveKind.ShootOpponent, WithSaw: true, WithCuffs: true), moves);
    }

    // Wasting the saw on a blank is only considered when the dealer could steal it.
    [Fact]
    public void SawOnABlankOnlyWhenTheOpponentCouldStealIt()
    {
        const string json = """{ "live": 1, "blank": 2, "known": ["Blank"], "playerHp": 3, "dealerHp": 3, "maxHp": 3, "playerItems": { "Handsaw": 1 }, "dealerItems": { "Adrenaline": ADR } }""";
        var safe = Parse(json.Replace("ADR", "0"));
        Assert.DoesNotContain(Solver.LegalMoves(safe), m => m.WithSaw);
        // With Adrenaline the dealer could steal the saw, so spending it can be worth it: keep the move.
        var risky = Parse(json.Replace("ADR", "1"));
        Assert.Contains(new Move(MoveKind.ShootOpponent, WithSaw: true), Solver.LegalMoves(risky));
    }
}

/// <summary>Positions where a filter once hid the best move; they must keep finding it.</summary>
public class MoveFilterRegressionTests
{
    // Using up the saw can stop the dealer from stealing it with adrenaline.
    [Fact]
    public void SpendingTheSawCanDenyAnAdrenalineSteal()
    {
        // Dealer on 1 HP: the saw adds nothing to the shot, but if the shell is blank the dealer could
        // steal a kept saw and shoot the player (2 HP) with the last shell for 2. So the saw shot must stay.
        var s = StateDto.Parse("""{ "live": 1, "blank": 1, "playerHp": 2, "dealerHp": 1, "maxHp": 2, "playerItems": { "Handsaw": 1 }, "dealerItems": { "Adrenaline": 1 } }""");
        var rows = new Solver { Dealer = DealerModel.Perfect }.Analyze(s, 5000);
        double withSaw = rows.Single(r => r.Move == new Move(MoveKind.ShootOpponent, WithSaw: true)).WinChance;
        double plain = rows.Single(r => r.Move == new Move(MoveKind.ShootOpponent)).WinChance;
        Assert.True(withSaw > plain + 0.1, $"{withSaw} vs {plain}");
    }
}
