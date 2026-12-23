using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>How the advice orders moves the numbers can't separate.</summary>
public class TieBreakTests
{
    private static GameState State(int live, int blank, int hp = 3, int max = 4)
    {
        var s = new GameState { Live = live, Blank = blank, PlayerHp = hp, DealerHp = 1, MaxHp = max };
        s.Normalize();
        return s;
    }

    private static MoveValue Value(Move m, double chance) => new(m, chance);

    // Even when shooting is a certain win, looking first is advised.
    [Fact]
    public void ACertainWinLooksFirst()
    {
        var s = State(1, 2);
        s.PlayerItems[(int)Item.MagnifyingGlass] = 1;
        s.PlayerItems[(int)Item.Handsaw] = 1;
        s.PlayerItems[(int)Item.Handcuffs] = 1;
        var ranked = Recommender.Rank(s, [
            Value(new Move(MoveKind.ShootOpponent, Item.Handcuffs, WithSaw: true, WithCuffs: true), 1),
            Value(new Move(MoveKind.UseItem, Item.MagnifyingGlass), 1),
        ]);
        Assert.Equal(Item.MagnifyingGlass, ranked[0].Move.Item);
    }

    // A certain win on a known blank shoots yourself.
    [Fact]
    public void ACertainWinOnAKnownBlankShootsYourself()
    {
        var s = State(1, 1);
        s.Known[0] = ShellKnowledge.Blank;
        var ranked = Recommender.Rank(s, [
            Value(new Move(MoveKind.ShootOpponent), 1),
            Value(new Move(MoveKind.ShootSelf), 1),
        ]);
        Assert.Equal(MoveKind.ShootSelf, ranked[0].Move.Kind);
    }

    // "Either shot" on a known blank only when keeping the turn doesn't matter.
    [Fact]
    public void AKnownBlankSaysEitherShotOnlyWhenTheTurnDoesNotMatter()
    {
        var s = State(1, 1);
        s.Known[0] = ShellKnowledge.Blank;
        MoveValue[] tied = [
            Value(new Move(MoveKind.ShootOpponent), 1),
            Value(new Move(MoveKind.ShootSelf), 1),
        ];

        // The same score, but a blank at him hands an uncuffed dealer a turn: shoot yourself.
        var free = BuckshotAdvisor.Core.Overlay.Advice.From(s, tied, depth: 2, exact: true);
        Assert.Equal("Shoot yourself", free.Options[0].Move);

        // A cuffed dealer skips that turn, so the target makes no difference.
        s.DealerCuffed = true;
        var same = BuckshotAdvisor.Core.Overlay.Advice.From(s, tied, depth: 2, exact: true);
        Assert.Equal("Shoot yourself / the dealer", same.Options[0].Move);
        s.DealerCuffed = false;

        // The last shell: nobody moves after it.
        var last = State(0, 1);
        last.Known[0] = ShellKnowledge.Blank;
        var end = BuckshotAdvisor.Core.Overlay.Advice.From(last, [
            Value(new Move(MoveKind.ShootOpponent), 0.6),
            Value(new Move(MoveKind.ShootSelf), 0.6),
        ], depth: 1, exact: true);
        Assert.Equal("Shoot yourself / the dealer", end.Options[0].Move);

        var keepTurn = BuckshotAdvisor.Core.Overlay.Advice.From(s, [
            Value(new Move(MoveKind.ShootSelf), 0.7),
            Value(new Move(MoveKind.ShootOpponent), 0.5),
        ], depth: 2, exact: true);
        Assert.Equal("Shoot yourself", keepTurn.Options[0].Move);
    }

    // Adrenaline advice says what to take and what comes next.
    [Fact]
    public void AnAdrenalineStealSaysWhatComesNext()
    {
        var s = State(3, 0, hp: 3);
        s.DealerHp = 2;
        s.PlayerItems[(int)Item.Adrenaline] = 1;
        s.DealerItems[(int)Item.Handsaw] = 1;
        s.DealerItems[(int)Item.MagnifyingGlass] = 1;
        Assert.Equal(", then shoot the dealer", Recommender.FollowUp(s, new Move(MoveKind.UseItem, Item.Adrenaline, Item.Handsaw)));
        s.Live = 2; s.Blank = 1;
        Assert.Equal(", then decide", Recommender.FollowUp(s, new Move(MoveKind.UseItem, Item.Adrenaline, Item.MagnifyingGlass)));
        Assert.Equal("", Recommender.FollowUp(s, new Move(MoveKind.ShootOpponent)));
    }

    // Cigarettes go first only when it's nearly a tie.
    [Fact]
    public void CigarettesGoFirstOnANearTieOnly()
    {
        var s = State(2, 2, hp: 2);
        s.PlayerItems[(int)Item.Cigarettes] = 1;
        var close = Recommender.Rank(s, [
            Value(new Move(MoveKind.ShootOpponent), 0.60),
            Value(new Move(MoveKind.UseItem, Item.Cigarettes), 0.595),
        ]);
        Assert.Equal(Item.Cigarettes, close[0].Move.Item);

        var far = Recommender.Rank(s, [
            Value(new Move(MoveKind.ShootOpponent), 0.60),
            Value(new Move(MoveKind.UseItem, Item.Cigarettes), 0.50),
        ]);
        Assert.Equal(MoveKind.ShootOpponent, far[0].Move.Kind);
    }

    // Medicine that is needed anyway goes first on the last point of health: a look, an inverter and the shots wait.
    [Theory]
    [InlineData(1, 0.60, true)]
    [InlineData(1, 0.5999, false)] // something else can still save the gamble
    [InlineData(2, 0.60, false)]   // it can't kill yet
    public void NeededMedicineGoesFirstOnTheLastPoint(int hp, double medicine, bool first)
    {
        var s = State(2, 2, hp: hp);
        s.PlayerItems[(int)Item.ExpiredMedicine] = s.PlayerItems[(int)Item.Inverter] = s.PlayerItems[(int)Item.MagnifyingGlass] = 1;
        var ranked = Recommender.Rank(s, [
            Value(new Move(MoveKind.UseItem, Item.Inverter), 0.60),
            Value(new Move(MoveKind.UseItem, Item.MagnifyingGlass), 0.60),
            Value(new Move(MoveKind.UseItem, Item.ExpiredMedicine), medicine),
            Value(new Move(MoveKind.ShootOpponent), 0.50),
        ]);
        Assert.Equal(first ? Item.ExpiredMedicine : Item.MagnifyingGlass, ranked[0].Move.Item);
        Assert.Contains(ranked.Take(Recommender.BestShotSlot + 1), m => m.Move.Kind == MoveKind.ShootOpponent);
    }

    // Cigarettes still go before it: they take the player off the last point.
    [Fact]
    public void CigarettesGoBeforeNeededMedicine()
    {
        var s = State(2, 2, hp: 1);
        s.PlayerItems[(int)Item.ExpiredMedicine] = s.PlayerItems[(int)Item.Cigarettes] = 1;
        var ranked = Recommender.Rank(s, [
            Value(new Move(MoveKind.UseItem, Item.ExpiredMedicine), 0.60),
            Value(new Move(MoveKind.UseItem, Item.Cigarettes), 0.595),
        ]);
        Assert.Equal(Item.Cigarettes, ranked[0].Move.Item);
    }

    // The search's own numbers: flipping the shell first comes to the same, and only wastes time if the medicine kills.
    [Fact]
    public void MedicineGoesBeforeTheInverterOnTheSearchsOwnNumbers()
    {
        var s = StateDto.Parse("""
            { "live": 1, "blank": 1, "playerHp": 1, "dealerHp": 3, "maxHp": 3, "doubleOrNothing": true, "itemsPerBox": 2, "loadIndex": 1,
              "playerItems": { "Inverter": 1, "ExpiredMedicine": 1 }, "dealerItems": { "Adrenaline": 1 },
              "playerTray": ["ExpiredMedicine", "Inverter"], "dealerTray": ["Adrenaline"] }
            """);
        var moves = new Solver().Analyze(s, 20_000);
        double Of(Item item) => moves.Single(m => m.Move == new Move(MoveKind.UseItem, item)).WinChance;
        Assert.Equal(Of(Item.Inverter), Of(Item.ExpiredMedicine), 9);
        Assert.Equal(Item.ExpiredMedicine, Recommender.Rank(s, moves)[0].Move.Item);
    }
}
