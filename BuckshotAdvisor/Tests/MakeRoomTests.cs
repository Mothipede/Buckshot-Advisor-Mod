using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>Round 3, last shell, tray too full for the next box of 4: a spare item can be worth less than its place.</summary>
public class MakeRoomTests
{
    private static GameState LastShell(bool live, int hp, int dealerHp, params Item[] tray)
    {
        var s = new GameState
        {
            Live = live ? 1 : 0, Blank = live ? 0 : 1, Known = new ShellKnowledge[1], PlayerHp = hp, DealerHp = dealerHp, MaxHp = 6,
            SuddenDeath = true, ItemsPerBox = 4, LoadIndex = 1,
        };
        foreach (var item in tray) s.PlayerItems[(int)item]++;
        s.LayTrays([.. tray], []);
        return s;
    }

    private static List<MoveValue> Ranked(GameState s) => Recommender.Rank(s, new Solver().Analyze(s));

    private static readonly Move Cuffed = new(MoveKind.ShootOpponent, WithCuffs: true), SawnBlank = new(MoveKind.ShootOpponent, WithSaw: true);

    // On the last health point a fifth item costs far more than a spare pair of cuffs is worth.
    [Fact]
    public void SpareCuffsMakeRoomOnTheLastHealthPoint()
    {
        var s = LastShell(live: true, 1, 6, Item.Handcuffs, Item.MagnifyingGlass, Item.Beer, Item.Handcuffs, Item.MagnifyingGlass);
        var ranked = Ranked(s);
        Assert.Equal(Cuffed, ranked[0].Move);
        Assert.True(ranked[0].WinChance > ranked.Single(m => m.Move == new Move(MoveKind.ShootOpponent)).WinChance + 0.02);
    }

    // A blank with a sawn-off barrel goes at the dealer.
    [Fact]
    public void ASpareSawGoesWithABlankAtTheDealer()
    {
        var s = LastShell(live: false, 1, 4, Item.MagnifyingGlass, Item.Beer, Item.Handsaw, Item.Beer, Item.Handsaw);
        Assert.Equal(SawnBlank, Ranked(s)[0].Move);
        Assert.DoesNotContain(Solver.LegalMoves(s), m => m is { Kind: MoveKind.ShootSelf, WithSaw: true });
    }

    // With room for the whole box, or outside round 3, nothing is used up on the last shell.
    [Fact]
    public void NothingIsUsedUpWhenTheBoxFits()
    {
        Item[] tray = [Item.MagnifyingGlass, Item.Beer, Item.Handsaw, Item.Handcuffs];
        Assert.Equal([new Move(MoveKind.ShootSelf)], Solver.LegalMoves(LastShell(live: false, 1, 4, tray)));
        var round2 = LastShell(live: false, 1, 4, [.. tray, Item.Beer]);
        round2.SuddenDeath = false;
        round2.MaxHp = 4;
        Assert.Equal([new Move(MoveKind.ShootSelf)], Solver.LegalMoves(round2));
    }

    // The shot that wins the match needs no help.
    [Fact]
    public void NoRoomIsMadeBeforeTheWinningShot()
    {
        var s = LastShell(live: true, 3, 1, Item.Handcuffs, Item.Handcuffs, Item.MagnifyingGlass, Item.Beer, Item.Beer);
        Assert.Equal([new Move(MoveKind.ShootOpponent)], Solver.LegalMoves(s));
    }

    // Whatever the tray, an item only goes when that gains enough.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnItemOnlyGoesForAClearGain(bool live)
    {
        int made = 0, kept = 0;
        var random = new Random(5);
        for (int i = 0; i < 300; i++)
        {
            Item[] kinds = [Item.MagnifyingGlass, Item.Beer, Item.Handsaw, Item.Handcuffs];
            var tray = Enumerable.Range(0, random.Next(5, 9)).Select(_ => kinds[random.Next(kinds.Length)]).ToArray();
            var s = LastShell(live, new[] { 1, 3, 4, 5, 6 }[random.Next(5)], random.Next(3, 7), tray);
            var ranked = Ranked(s);
            var usual = ranked.Where(m => !Solver.OnlyMakesRoom(s, m.Move)).Max(m => m.WinChance);
            if (Solver.OnlyMakesRoom(s, ranked[0].Move)) { made++; Assert.True(ranked[0].WinChance >= usual + Recommender.RoomMargin); }
            else if (ranked.Max(m => m.WinChance) > usual) kept++;
        }
        Assert.True(made > 20 && kept > 20, $"{made} {kept}");
    }

    [Fact]
    public void TheReasonIsGiven()
    {
        var s = LastShell(live: true, 1, 6, Item.Handcuffs, Item.MagnifyingGlass, Item.Beer, Item.Handcuffs, Item.MagnifyingGlass);
        var solver = new Solver();
        var why = Explainer.ExplainTop(s, Recommender.Rank(s, solver.Analyze(s)), 2, solver);
        Assert.Contains(why[0].Lines, l => l.Contains("makes room"));
        Assert.DoesNotContain(why[1].Lines, l => l.Contains("makes room"));
    }
}
