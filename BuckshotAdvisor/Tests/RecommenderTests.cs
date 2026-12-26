using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>How the solver's ranking becomes the advice shown (<see cref="Core.Recommender"/>).</summary>
public class RecommenderTests
{
    private static readonly Move Look = new(MoveKind.UseItem, Item.MagnifyingGlass);
    private static readonly Move Phone = new(MoveKind.UseItem, Item.BurnerPhone);
    private static readonly Move ShootSelf = new(MoveKind.ShootSelf);
    private static readonly Move ShootDealer = new(MoveKind.ShootOpponent);

    private static GameState State(string json) => StateDto.Parse(json);

    // The position from the real game: 1 live, 2 blank, only a magnifying glass, you 2 HP, dealer 1.
    private const string RealGame = """{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 1, "maxHp": 4, "playerItems": { "MagnifyingGlass": 1 } }""";

    // From a real game: only blanks left, dealer on 2 HP, and you hold an inverter and a handsaw.
    // Shooting yourself on a blank also wins in the end, but inverting and sawing wins right now.
    [Fact]
    public void ACertainWinTakesTheShortestLine()
    {
        var state = State("""{ "live": 0, "blank": 3, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "Inverter": 1, "Handsaw": 1 }, "dealerItems": { "Adrenaline": 1 } }""");
        var ranked = Recommender.Rank(state, new Solver().Analyze(state.Clone(), 2000));
        Assert.Equal(new Move(MoveKind.UseItem, Item.Inverter), ranked[0].Move);

        var inverted = Rules.Apply(state, ranked[0].Move).Single().S.Clone();
        var next = Recommender.Rank(inverted, new Solver().Analyze(inverted.Clone(), 2000));
        Assert.Equal(new Move(MoveKind.ShootOpponent, WithSaw: true), next[0].Move);
    }

    // Dealer on 1 HP, a known blank then a known live, and inverters in hand. Shooting yourself and then
    // the dealer wins too, but inverting and shooting him wins in as many moves with one shot fewer (the gun is picked up once).
    [Fact]
    public void ACertainWinPrefersTheLineWithFewerShots()
    {
        var state = State("""{ "live": 1, "blank": 1, "playerHp": 2, "dealerHp": 1, "maxHp": 2, "known": [2, 1], "playerItems": { "Inverter": 3, "MagnifyingGlass": 1 } }""");
        var ranked = Recommender.Rank(state, new Solver().Analyze(state.Clone(), 2000));
        Assert.Equal(new Move(MoveKind.UseItem, Item.Inverter), ranked[0].Move);

        var inverted = Rules.Apply(state, ranked[0].Move).Single().S.Clone();
        var next = Recommender.Rank(inverted, new Solver().Analyze(inverted.Clone(), 2000));
        Assert.Equal(ShootDealer, next[0].Move);
    }

    // Same position with a beer as well: racking the blank out and inverting it both kill the dealer
    // with one shot, so the advice names both.
    [Fact]
    public void BeerAndInverterTiedOnAKnownBlankAreBothNamed()
    {
        var state = State("""{ "live": 1, "blank": 1, "playerHp": 2, "dealerHp": 1, "maxHp": 2, "known": [2, 1], "playerItems": { "Inverter": 1, "Beer": 1 } }""");
        var solver = new Solver();
        var advice = Advice.From(state, solver.Analyze(state.Clone(), 2000), solver);
        Assert.Equal(Advice.EitherEject, advice.Best!.Move);
    }

    // Only one of the two in hand (the dealer holding the other doesn't count): the advice names just that one.
    [Theory]
    [InlineData("""{ "live": 1, "blank": 1, "playerHp": 3, "dealerHp": 1, "maxHp": 3, "known": [2, 1], "playerItems": { "Inverter": 1, "MagnifyingGlass": 1, "Cigarettes": 1 }, "dealerItems": { "Beer": 1, "Inverter": 1, "Cigarettes": 1 } }""", "Use Inverter")]
    [InlineData("""{ "live": 1, "blank": 1, "playerHp": 2, "dealerHp": 2, "maxHp": 3, "known": [2, 1], "sawActive": true, "playerItems": { "Beer": 1, "Handcuffs": 1, "BurnerPhone": 1 }, "dealerItems": { "MagnifyingGlass": 1, "Inverter": 1 } }""", "Use Beer")]
    public void BeerOrInverterNamesOnlyTheItemInHand(string json, string expected)
    {
        var state = State(json);
        var solver = new Solver();
        var advice = Advice.From(state, solver.Analyze(state.Clone(), 2000), solver);
        Assert.Equal(expected, advice.Best!.Move);
    }

    // With the dealer on 2 HP the inverted live only takes one: racking the blank out is no quicker, so no tie is shown.
    [Fact]
    public void BeerOrInverterIsNotNamedWithoutAQuickKill()
    {
        var state = State("""{ "live": 2, "blank": 1, "playerHp": 3, "dealerHp": 2, "maxHp": 3, "known": [2, 1, 1], "playerItems": { "Inverter": 1, "Beer": 1 } }""");
        var solver = new Solver();
        var advice = Advice.From(state, solver.Analyze(state.Clone(), 2000), solver);
        Assert.NotEqual(Advice.EitherEject, advice.Best!.Move);
    }

    // Known live, blank, blank, live, blank; dealer on 2 HP with cuffs and two inverters. Shooting him now
    // is 100% against the game's dealer, but a perfect one could cuff you and invert both blanks. Taking
    // his cuffs first wins whatever he does, so that goes first.
    [Fact]
    public void ASureWinPrefersTheLineThatSurvivesAPerfectDealer()
    {
        var state = State("""{ "live": 2, "blank": 3, "playerHp": 4, "dealerHp": 2, "maxHp": 4, "known": [1, 2, 2, 1, 2], "itemsPerBox": 2, "playerItems": { "Cigarettes": 1, "Adrenaline": 1, "BurnerPhone": 1, "ExpiredMedicine": 1, "Beer": 2, "MagnifyingGlass": 1 }, "dealerItems": { "MagnifyingGlass": 1, "Handcuffs": 1, "ExpiredMedicine": 1, "Inverter": 2 } }""");
        var moves = new Solver().Analyze(state.Clone(), 5000);
        Assert.Equal(1.0, moves.Single(m => m.Move == ShootDealer).WinChance, 9);
        var ranked = Recommender.Rank(state, moves);
        Assert.Equal(new Move(MoveKind.UseItem, Item.Adrenaline, Item.Handcuffs), ranked[0].Move);
    }

    // With both sides on the last point, the advice is to look first.
    [Fact]
    public void OnTheLastPointTheAdviceIsToLookFirst()
    {
        var state = State("""{ "live": 1, "blank": 2, "playerHp": 1, "dealerHp": 1, "maxHp": 4, "playerItems": { "MagnifyingGlass": 1 } }""");
        var solver = new Solver();
        var advice = Advice.From(state, solver.Analyze(state, 60_000), solver);

        Assert.Equal("Use Magnifying Glass, then decide", advice.Best!.Move);
    }

    // Looking goes first when it's nearly as good as the best move.
    [Fact]
    public void ANearTiedLookGoesFirst()
    {
        var state = State(RealGame);
        var ranked = Recommender.Rank(state, [new(ShootSelf, 0.8155), new(Look, 0.815), new(ShootDealer, 0.667)]);

        Assert.Equal([Look, ShootSelf, ShootDealer], ranked.Select(m => m.Move));
    }

    // A look needs to be closer than the other near ties: 0.2 points behind is too far.
    [Fact]
    public void ALookJustOutsideItsMarginStaysWhereItIs()
    {
        var state = State(RealGame);
        var moves = new List<MoveValue> { new(ShootSelf, 0.817), new(Look, 0.815), new(ShootDealer, 0.667) };

        Assert.Equal(moves, Recommender.Rank(state, moves));
    }

    // A clearly worse look isn't moved up.
    [Fact]
    public void AClearlyWorseLookStaysWhereItIs()
    {
        var state = State(RealGame);
        var moves = new List<MoveValue> { new(ShootSelf, 0.85), new(Look, 0.80), new(ShootDealer, 0.667) };

        Assert.Equal(moves, Recommender.Rank(state, moves));
    }

    // No magnifier advice when the counts already say what the shell is.
    [Fact]
    public void NoLookWhenTheCountsAlreadyTellYou()
    {
        // 0 live, 1 blank: the chambered shell is a blank, the glass shows nothing new.
        var state = State("""{ "live": 0, "blank": 1, "playerHp": 2, "dealerHp": 1, "maxHp": 4, "playerItems": { "MagnifyingGlass": 1 } }""");
        var moves = new List<MoveValue> { new(ShootSelf, 0.5), new(ShootDealer, 0.5), new(Look, 0.5) };

        Assert.Equal(moves, Recommender.Rank(state, moves));
    }

    // The phone goes first only if the shells it could show aren't all the same.
    [Fact]
    public void ThePhoneGoesFirstOnlyWhenTheHiddenShellsAreMixed()
    {
        var mixed = State("""{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "BurnerPhone": 1 } }""");
        var allLive = State("""{ "live": 3, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "BurnerPhone": 1 } }""");
        var moves = new List<MoveValue> { new(ShootDealer, 0.6), new(Phone, 0.6) };

        Assert.Equal(Phone, Recommender.Rank(mixed, moves)[0].Move);
        Assert.Equal(moves, Recommender.Rank(allLive, moves));
    }

    // The dealer's moves are not reordered.
    [Fact]
    public void TheDealersMovesAreLeftAlone()
    {
        var state = State("""{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "turn": "Dealer", "dealerItems": { "MagnifyingGlass": 1 } }""");
        var moves = new List<MoveValue> { new(ShootDealer, 0.4), new(Look, 0.405) };

        Assert.Equal(moves, Recommender.Rank(state, moves));
    }

    // Moves are worded the way a player would say them.
    [Theory]
    [InlineData(MoveKind.UseItem, Item.MagnifyingGlass, "Use Magnifying Glass, then decide")]
    [InlineData(MoveKind.UseItem, Item.BurnerPhone, "Use Burner Phone, then decide")]
    [InlineData(MoveKind.UseItem, Item.ExpiredMedicine, "Use Expired Medicine")]
    [InlineData(MoveKind.ShootSelf, null, "Shoot yourself")]
    public void MovesReadLikeAPlayerWouldSayThem(MoveKind kind, Item? item, string expected) =>
        Assert.Equal(expected, Recommender.Describe(new Move(kind, item)));

    // The dealer's magnifier move is just "Use Magnifying Glass", with no "then decide".
    [Fact]
    public void TheDealerJustUsesTheGlass() =>
        Assert.Equal("Use Magnifying Glass", Recommender.Describe(Look, Side.Dealer));

    // Ranking doesn't change the state it's given.
    [Fact]
    public void RankingLeavesTheCallersStateAlone()
    {
        var state = new GameState { Live = 1, Blank = 2, PlayerHp = 2, DealerHp = 1, MaxHp = 4 };
        state.PlayerItems[(int)Item.MagnifyingGlass] = 1;
        var ranked = Recommender.Rank(state, [new(ShootSelf, 0.8), new(Look, 0.8)]);

        Assert.Equal(Look, ranked[0].Move);
        Assert.Empty(state.Known); // not normalized behind the caller's back
    }

    private static readonly Move CuffShootDealer = new(MoveKind.ShootOpponent, WithCuffs: true);
    private static readonly Move Smoke = new(MoveKind.UseItem, Item.Cigarettes);

    // With the dealer on 1 HP, a nearly-as-good shot at him goes first.
    [Fact]
    public void ANearTiedShotAtADealerOnOneHpGoesFirst()
    {
        var state = State("""{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 1, "maxHp": 4 }""");

        Assert.Equal(ShootDealer, Recommender.Rank(state, [new(ShootSelf, 0.80), new(ShootDealer, 0.795)])[0].Move);
        Assert.Equal(ShootSelf, Recommender.Rank(state, [new(ShootSelf, 0.80), new(ShootDealer, 0.75)])[0].Move);
    }

    // No kill-shot preference when the shell is surely blank.
    [Fact]
    public void NoKillShotPreferenceOnASureBlank()
    {
        var state = State("""{ "live": 0, "blank": 2, "playerHp": 2, "dealerHp": 1, "maxHp": 4 }""");
        var moves = new List<MoveValue> { new(ShootSelf, 0.80), new(ShootDealer, 0.795) };

        Assert.Equal(moves, Recommender.Rank(state, moves));
    }

    // Spare cuffs are put on before a nearly-tied shot.
    [Fact]
    public void SpareCuffsGoOnANearTiedShot()
    {
        var spare = State("""{ "live": 2, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "Handcuffs": 2 } }""");
        var single = State("""{ "live": 2, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "Handcuffs": 1 } }""");
        var moves = new List<MoveValue> { new(ShootDealer, 0.80), new(CuffShootDealer, 0.792), new(ShootSelf, 0.5) };

        Assert.Equal([CuffShootDealer, ShootDealer, ShootSelf], Recommender.Rank(spare, moves).Select(m => m.Move));
        Assert.Equal(moves, Recommender.Rank(single, moves));
        // Clearly worse with cuffs: the numbers win.
        var apart = new List<MoveValue> { new(ShootDealer, 0.80), new(CuffShootDealer, 0.75) };
        Assert.Equal(apart, Recommender.Rank(spare, apart));
    }

    // Two known blanks: shot at yourself they cost nothing, so the cuffs are kept while that scores as well.
    [Fact]
    public void SpareCuffsAreKeptOnAKnownBlankAtYourself()
    {
        var blanks = State("""{ "live": 0, "blank": 2, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "Handcuffs": 2 } }""");
        var tied = new List<MoveValue> { new(ShootDealer, 0.80), new(ShootSelf, 0.80), new(CuffShootDealer, 0.798) };
        Assert.Equal(ShootSelf, Recommender.Rank(blanks, tied)[0].Move);

        // Cuffing scores higher: it still goes first.
        var better = new List<MoveValue> { new(CuffShootDealer, 0.80), new(ShootSelf, 0.79), new(ShootDealer, 0.78) };
        Assert.Equal(CuffShootDealer, Recommender.Rank(blanks, better)[0].Move);
    }

    // Cuffs aren't added in front of a known live shot.
    [Fact]
    public void SpareCuffsStayOnAKnownLiveShot()
    {
        var known = State("""{ "live": 2, "blank": 1, "known": ["Live", "Unknown", "Unknown"], "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "Handcuffs": 2 } }""");
        var moves = new List<MoveValue> { new(ShootDealer, 0.80), new(CuffShootDealer, 0.795), new(ShootSelf, 0.5) };

        Assert.Equal(CuffShootDealer, Recommender.Rank(known, moves)[0].Move);
    }

    // A kill shot doesn't jump ahead of a better item move.
    [Fact]
    public void AKillShotDoesNotJumpAheadOfAnItemUse()
    {
        // Smoking keeps the turn, so the shot at a dealer on 1 HP is still there right after.
        var state = State("""{ "live": 2, "blank": 1, "playerHp": 2, "dealerHp": 1, "maxHp": 4, "playerItems": { "Cigarettes": 1 } }""");
        var moves = new List<MoveValue> { new(Smoke, 0.90), new(ShootDealer, 0.90), new(ShootSelf, 0.5) };

        Assert.Equal(Smoke, Recommender.Rank(state, moves)[0].Move);
    }

    // Smoking for free stays the advice at the top.
    [Fact]
    public void FreeSmokingStaysTheAdviceAtTheRoot()
    {
        var state = State("""{ "live": 2, "blank": 1, "playerHp": 1, "dealerHp": 1, "maxHp": 4, "playerItems": { "Cigarettes": 1 } }""");
        var moves = new Solver().Analyze(state, 5000);

        Assert.Equal(Smoke, moves[0].Move);
    }
    // Item advice also shows what shooting now would give.
    [Fact]
    public void ItemAdviceAlwaysShowsWhatShootingWouldGive()
    {
        var state = State("""{ "live": 2, "blank": 1, "playerHp": 2, "dealerHp": 3, "maxHp": 4 }""");
        var beer = new Move(MoveKind.UseItem, Item.Beer);
        var pills = new Move(MoveKind.UseItem, Item.ExpiredMedicine);
        var ranked = Recommender.Rank(state, [new(Smoke, 0.9), new(beer, 0.85), new(pills, 0.84), new(ShootDealer, 0.7), new(ShootSelf, 0.6)]);

        Assert.Equal([Smoke, beer, ShootDealer, pills, ShootSelf], ranked.Select(m => m.Move));
    }

    // The solver also rates not smoking.
    [Fact]
    public void TheSolverRatesNotSmokingToo()
    {
        // Below max HP the search just smokes, but the advice should still say what shooting gives.
        var state = State("""{ "live": 2, "blank": 1, "playerHp": 1, "dealerHp": 3, "maxHp": 4, "playerItems": { "Cigarettes": 1 } }""");
        var moves = new Solver().Analyze(state, 5000);

        Assert.Equal(Smoke, moves[0].Move);
        Assert.Contains(moves, m => m.Move.Kind == MoveKind.ShootOpponent);
        var ranked = Recommender.Rank(state, moves);
        Assert.Contains(ranked.Take(1 + Recommender.BestShotSlot), m => m.Move.Kind != MoveKind.UseItem);
    }

    // Stolen items are named with spaces too ("Magnifying Glass", not "MagnifyingGlass").
    [Fact]
    public void StolenItemsGetSpacedNamesToo() =>
        Assert.Equal("Adrenaline: steal Magnifying Glass", Recommender.Describe(new Move(MoveKind.UseItem, Item.Adrenaline, Item.MagnifyingGlass)));
}
