using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>Last shell, tray too full for the next box: a spare item can be worth less than its place.</summary>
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

    // ----- double or nothing: the next box has 2 to 5 items, all as likely -----

    private static GameState LastShellDon(bool live, int hp, int dealerHp, params Item[] tray)
    {
        var s = LastShell(live, hp, dealerHp, tray);
        (s.SuddenDeath, s.DoubleOrNothing, s.MaxHp, s.ItemsPerBox) = (false, true, 4, 2);
        return s;
    }

    private static readonly Item[] Eight =
        [Item.MagnifyingGlass, Item.Beer, Item.Handsaw, Item.Handcuffs, Item.BurnerPhone, Item.Handsaw, Item.Beer, Item.MagnifyingGlass];

    [Theory]
    [InlineData(3, 0)]
    [InlineData(4, 0.25)]
    [InlineData(6, 1.5)]
    [InlineData(8, 3.5)]
    public void EverySizeOfTheNextBoxCountsTheSame(int held, double lost) =>
        Assert.Equal(lost, ReloadDon.ItemsInTheWay(LastShellDon(false, 2, 4, Eight[..held])));

    // The game lays out five loads and repeats the fifth, so from there on the next box is as large as this one.
    [Theory]
    [InlineData(3, 1.5)]
    [InlineData(4, 0)]
    [InlineData(5, 0)]
    public void TheLastLoadsBoxRepeats(int load, double lost)
    {
        var s = LastShellDon(false, 2, 4, Eight[..6]);
        s.LoadIndex = load;
        Assert.Equal(lost, ReloadDon.ItemsInTheWay(s));
        s.ItemsPerBox = 5;
        Assert.Equal(load < 4 ? 1.5 : 3, ReloadDon.ItemsInTheWay(s));
        s.ItemsPerBox = 0; // an older bridge doesn't say
        Assert.Equal(1.5, ReloadDon.ItemsInTheWay(s));
    }

    [Fact]
    public void RoomIsOnlyMadeInDoubleOrNothingFromSixItemsOn()
    {
        Assert.Contains(SawnBlank, Solver.LegalMoves(LastShellDon(false, 2, 4, Eight[..6])));
        Assert.Equal([new Move(MoveKind.ShootSelf)], Solver.LegalMoves(LastShellDon(false, 2, 4, Eight[..5])));
    }

    // A live that wins the round, sawn off or not, takes nothing along that it doesn't need.
    [Fact]
    public void AWinningShotWastesNothingInDoubleOrNothing()
    {
        for (int dealerHp = 1; dealerHp <= 2; dealerHp++)
        {
            var s = LastShellDon(true, 2, dealerHp, Eight);
            Assert.DoesNotContain(Solver.LegalMoves(s), m => m.WithCuffs || m.Item == Item.BurnerPhone);
            Assert.Equal(1, Ranked(s)[0].WinChance);
        }
    }

    // The dealer's adrenaline already lists some of these moves: none may come twice.
    [Fact]
    public void NoMoveIsListedTwice()
    {
        var random = new Random(8);
        for (int i = 0; i < 2000; i++)
        {
            var tray = Eight.OrderBy(_ => random.Next()).Take(random.Next(5, 9)).ToArray();
            var s = LastShellDon(random.Next(2) == 0, random.Next(1, 5), random.Next(1, 5), tray);
            if (random.Next(2) == 0) s.DealerItems[(int)Item.Adrenaline] = 1;
            var moves = Solver.LegalMoves(s);
            Assert.Equal(moves.Count, moves.Distinct().Count());
        }
    }

    [Fact]
    public void AnItemOnlyGoesForAClearGainInDoubleOrNothing()
    {
        int made = 0;
        var random = new Random(5);
        for (int i = 0; i < 300; i++)
        {
            var tray = Eight.OrderBy(_ => random.Next()).Take(random.Next(6, 9)).ToArray();
            var s = LastShellDon(random.Next(2) == 0, random.Next(1, 5), random.Next(1, 5), tray);
            var ranked = Ranked(s);
            if (!Solver.OnlyMakesRoom(s, ranked[0].Move)) continue;
            made++;
            Assert.True(ranked[0].WinChance >= ranked.Where(m => !Solver.OnlyMakesRoom(s, m.Move)).Max(m => m.WinChance) + Recommender.RoomMargin);
        }
        Assert.True(made > 10, $"{made}");
    }
}
