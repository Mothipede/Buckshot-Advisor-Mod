using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>The dealer's item loop and the learned end-of-load scores.</summary>
public class BrainTests
{
    private static GameState Table(int live, int blank, Item[] player, Item[] dealer, bool don = false, Side turn = Side.Dealer, int hp = 4, int maxHp = 4)
    {
        var s = new GameState
        {
            Live = live, Blank = blank, Known = new ShellKnowledge[live + blank],
            PlayerHp = hp, DealerHp = hp, MaxHp = maxHp, Turn = turn, DoubleOrNothing = don, ItemsPerBox = 2,
        };
        foreach (var i in player) s.PlayerItems[(int)i]++;
        foreach (var i in dealer) s.DealerItems[(int)i]++;
        s.LayTrays([.. player], [.. dealer]);
        return s;
    }

    private static Move Only(GameState s)
    {
        var (p, m) = Assert.Single(DealerPolicy.Choose(s));
        Assert.Equal(1, p);
        return m;
    }

    [Fact]
    public void HeGoesThroughHisTrayInTheOrderItWasDealt()
    {
        Assert.Equal(Item.Beer, Only(Table(2, 2, [], [Item.Beer, Item.MagnifyingGlass])).Item);
        Assert.Equal(Item.MagnifyingGlass, Only(Table(2, 2, [], [Item.MagnifyingGlass, Item.Beer])).Item);
    }

    [Fact]
    public void HeStealsInThePlayersOrderAfterHisOwnItems()
    {
        var steal = Only(Table(2, 2, [Item.Beer, Item.MagnifyingGlass], [Item.Adrenaline], don: true));
        Assert.Equal((Item.Adrenaline, Item.Beer), (steal.Item, steal.Stolen));
        Assert.Equal(Item.Handcuffs, Only(Table(2, 2, [Item.Beer], [Item.Adrenaline, Item.Handcuffs], don: true)).Item);
    }

    [Fact]
    public void RackingABlankHeKnewLeavesHimAimingAtHimself()
    {
        var s = Table(2, 2, [], [Item.Beer]);
        s.Known[0] = ShellKnowledge.Blank;
        s.DealerKnowsCurrent = true;
        var (_, after) = Assert.Single(Rules.Apply(s, Only(s)));
        Assert.True(after.DealerAimSelf);
        Assert.Equal(MoveKind.ShootSelf, Only(after).Kind);
        // The shot ends it.
        Assert.All(Rules.Apply(after, Only(after)), o => Assert.False(o.S.DealerAimSelf));
    }

    [Fact]
    public void ACigarettePackHeRemembersPutsHimOffMedicine()
    {
        var s = Table(2, 2, [], [Item.ExpiredMedicine], don: true, hp: 2);
        Assert.Equal(Item.ExpiredMedicine, Only(s).Item);
        s.DealerSawCigs = true;
        Assert.All(DealerPolicy.Choose(s), m => Assert.NotEqual(Item.ExpiredMedicine, m.M.Item));
    }

    [Fact]
    public void ACallThatCanOnlyMeanTheLastShellsIsRemembered()
    {
        // Three shells when he called, so it named one of the two behind; two are left now.
        var s = Table(1, 1, [], [], don: true);
        s.DealerCall = 2;
        var outcomes = Rules.Remember(s);
        Assert.Equal(1, outcomes.Sum(o => o.P), 12);
        // Either of the two gives both away.
        Assert.Equal(1, outcomes.Where(o => o.S.DealerKnowsCurrent).Sum(o => o.P), 12);
    }

    /// <summary>His own phone and a stolen one: he remembers both calls, checked against every pair they can be.</summary>
    [Theory]
    [InlineData(2, 2, 4, 3)] // the first call when five were left, the second with these four
    [InlineData(2, 1, 4, 3)]
    [InlineData(1, 3, 6, 5)]
    [InlineData(3, 2, 5, 4)]
    [InlineData(1, 1, 3, 2)]
    public void HeRemembersBothOfHisCalls(int live, int blank, int earlier, int last)
    {
        var s = Table(live, blank, [], [], don: true);
        (s.DealerEarlierCall, s.DealerCall) = (earlier, last);
        // Every order of the shells with every pair of calls; a call past the shells left named one that is gone.
        int n = live + blank;
        double knows = 0, cases = 0;
        for (int order = 0; order < 1 << n; order++)
        {
            if (System.Numerics.BitOperations.PopCount((uint)order) != live) continue;
            for (int a = 0; a < earlier; a++)
                for (int b = 0; b < last; b++)
                {
                    // Calls count from the shell in the chamber. A call made on this shell names a later one.
                    int second = last < n ? b + 1 : b;
                    var named = new[] { a, second }.Where(i => i < n).ToHashSet();
                    int liveLeft = 0, blankLeft = 0;
                    for (int i = 0; i < n; i++)
                        if (!named.Contains(i)) { if ((order >> i & 1) != 0) liveLeft++; else blankLeft++; }
                    cases++;
                    if (named.Contains(0) || liveLeft == 0 || blankLeft == 0) knows++;
                }
        }
        var outcomes = Rules.Remember(s);
        Assert.Equal(1, outcomes.Sum(o => o.P), 12);
        Assert.Equal(knows / cases, outcomes.Where(o => o.S.DealerKnowsCurrent).Sum(o => o.P), 12);
    }

    /// <summary>Unsure of a blank with one live left: his call named neither of them, which counts for the next shell too.</summary>
    [Fact]
    public void ACallThatLeftHimUnsureDidNotNameTheOnlyLive()
    {
        var s = Table(1, 3, [], [Item.Beer], don: true);
        s.DealerCall = 4;
        var unsure = Assert.Single(Rules.Remember(s), o => !o.S.DealerKnowsCurrent && o.S.Known[0] == ShellKnowledge.Blank).S;
        var next = Assert.Single(Rules.Apply(unsure, Only(unsure))).S;
        var outcomes = Rules.Remember(next);
        Assert.Equal(1, outcomes.Sum(o => o.P), 12);
        // The live is one of three, the call one of the two blanks beside it: two of the six cases name this shell.
        Assert.Equal(1.0 / 3, outcomes.Where(o => o.S.DealerKnowsCurrent).Sum(o => o.P), 12);
        // Never the live itself.
        Assert.DoesNotContain(outcomes, o => o.S.DealerKnowsCurrent && o.S.Known[0] == ShellKnowledge.Live);
        var forgets = next.Clone();
        forgets.DealerMissedOnly = false;
        Assert.NotEqual(forgets.Key(), next.Key());
    }

    [Fact]
    public void ASecondCallKeepsTheFirst()
    {
        var s = Table(3, 2, [Item.BurnerPhone], [Item.Adrenaline], don: true);
        s.DealerCall = 6;
        var (_, after) = Assert.Single(Rules.Apply(s, new Move(MoveKind.UseItem, Item.Adrenaline, Item.BurnerPhone)));
        Assert.Equal((6, 4), (after.DealerEarlierCall, after.DealerCall));
        Assert.NotEqual(WithoutEarlier(after).Key(), after.Key());
        // The live app keeps the same memory from the game's messages.
        var t = new KnowledgeTracker();
        t.Apply(new LoadMessage(3, 3, 4, 4, 4, [], []));
        t.State.DoubleOrNothing = true;
        t.Apply(new ItemMessage(Side.Dealer, Item.BurnerPhone, null));
        t.Apply(new ItemMessage(Side.Dealer, Item.Adrenaline, Item.BurnerPhone));
        Assert.Equal((5, 5), (t.State.DealerEarlierCall, t.State.DealerCall));

        static GameState WithoutEarlier(GameState s)
        {
            var n = s.Clone();
            n.DealerEarlierCall = 0;
            return n;
        }
    }

    [Fact]
    public void UsedItemsLeaveTheTrayOrder()
    {
        var s = Table(2, 2, [Item.Beer, Item.MagnifyingGlass, Item.Beer], [], turn: Side.Player);
        foreach (var (_, n) in Rules.Apply(s, new Move(MoveKind.UseItem, Item.Beer)))
            Assert.Equal([Item.MagnifyingGlass, Item.Beer], GameState.Unpack(n.PlayerOrder));
    }

    /// <summary>
    /// The key leaves the order of the trays out. That is only right while two positions of one load with the
    /// same items always have them in the same order.
    /// </summary>
    [Fact]
    public void WithinALoadPositionsWithTheSameKeyHaveTheSameTrays()
    {
        var r = new Random(5);
        int again = 0;
        for (int n = 0; n < 60; n++)
        {
            bool don = n % 2 == 0;
            Item[] Tray() => [.. Enumerable.Range(0, r.Next(3, 7)).Select(_ => (Item)r.Next(don ? GameState.ItemKinds : 5))];
            var orders = new Dictionary<UInt128, (uint, uint)>();
            var open = new Queue<GameState>([Table(r.Next(1, 3), r.Next(1, 3), Tray(), Tray(), don, Side.Player, 3)]);
            while (open.Count > 0 && orders.Count < 3000)
            {
                var s = open.Dequeue();
                if (s.Remaining == 0 || s.PlayerHp <= 0 || s.DealerHp <= 0) continue;
                if (orders.TryGetValue(s.Key(), out var before))
                {
                    again++;
                    Assert.Equal(before, (s.PlayerOrder, s.DealerOrder));
                    continue;
                }
                orders[s.Key()] = (s.PlayerOrder, s.DealerOrder);
                var moves = s.Turn == Side.Player ? Solver.LegalMoves(s, forceObvious: false) : [.. DealerPolicy.Choose(s).Select(m => m.M)];
                foreach (var m in moves)
                    foreach (var (_, next) in Rules.Apply(s, m)) open.Enqueue(next);
            }
        }
        Assert.True(again > 1000, $"only {again} positions came up twice");
    }

    [Fact]
    public void EveryItemCountHasItsOwnKey()
    {
        var keys = new HashSet<UInt128> { Table(2, 2, [], []).Key() };
        foreach (var item in Enum.GetValues<Item>())
            for (int n = 1; n <= 8; n++)
            {
                Item[] tray = [.. Enumerable.Repeat(item, n)];
                Assert.True(keys.Add(Table(2, 2, tray, []).Key()));
                Assert.True(keys.Add(Table(2, 2, [], tray).Key()));
                Assert.True(keys.Add(Table(2, 2, tray, tray).Key()));
            }
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(false, 6)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    public void GainingSomethingNeverLowersTheEndOfLoadScore(bool don, int maxHp)
    {
        var r = new Random(maxHp);
        int kinds = don ? GameState.ItemKinds : 5;
        int[] most = don ? [3, 1, 2, 3, 1, 1, 8, 2, 1] : [8, 2, 8, 8, 8];
        for (int n = 0; n < 5000; n++)
        {
            var s = new GameState
            {
                MaxHp = maxHp, PlayerHp = r.Next(1, maxHp + 1), DealerHp = r.Next(1, maxHp + 1),
                DoubleOrNothing = don, SuddenDeath = !don && maxHp == 6, LoadIndex = r.Next(5), ItemsPerBox = 4,
            };
            for (int k = r.Next(8); k > 0; k--) { int i = r.Next(kinds); if (s.PlayerItems[i] < most[i]) s.PlayerItems[i]++; }
            for (int k = r.Next(8); k > 0; k--) { int i = r.Next(kinds); if (s.DealerItems[i] < most[i]) s.DealerItems[i]++; }
            double score = Solver.Heuristic(s);
            Assert.InRange(score, 0, 1);

            var better = s.Clone();
            int item = r.Next(kinds);
            if (r.Next(3) == 0 && s.PlayerHp < maxHp) better.PlayerHp++;
            else if (r.Next(2) == 0 && s.DealerHp > 1) better.DealerHp--;
            // With a tray too full for the next box, one more item can cost a better one: past 4 of them in round 3,
            // and in double or nothing, where the box has 2 to 5, past 3.
            else if (s.PlayerItems[item] < most[item] && (don ? s.PlayerItems.Sum() < 3 : maxHp != 6 || s.PlayerItems.Sum() < 4)) better.PlayerItems[item]++;
            Assert.True(Solver.Heuristic(better) >= score - 1e-9, $"{score} dropped to {Solver.Heuristic(better)}");
        }
    }

    /// <summary>
    /// Beer that racks the last shell leaves a saw on the gun for the player's first shot of the next load: worth
    /// something, but less than one more saw in hand.
    /// </summary>
    [Theory]
    [InlineData(false, 4)]
    [InlineData(false, 6)]
    [InlineData(true, 4)]
    public void ASawLeftOnTheGunCounts(bool don, int maxHp)
    {
        GameState End(params Item[] mine)
        {
            var s = Table(0, 0, mine, [Item.Beer], don, Side.Player, maxHp, maxHp);
            (s.SuddenDeath, s.LoadIndex) = (maxHp == 6, 2);
            return s;
        }
        var sawed = End();
        sawed.SawActive = true;
        double none = Solver.Heuristic(End()), onGun = Solver.Heuristic(sawed), inHand = Solver.Heuristic(End(Item.Handsaw));
        Assert.InRange(onGun, none + 1e-4, inHand - 1e-4);
    }

    // The last blank with a saw on the gun: a shot would waste it, a beer keeps it for the next load.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BeerKeepsASawOnTheGunForTheNextLoad(bool don)
    {
        var beer = new Move(MoveKind.UseItem, Item.Beer);
        // You on 1, the dealer on 2: the first live of the next load wins with the saw on.
        var s = Table(0, 1, [Item.Beer], [], don, Side.Player, 1);
        (s.DealerHp, s.LoadIndex) = (2, 2);
        Assert.DoesNotContain(beer, Solver.LegalMoves(s));
        s.SawActive = true;
        Assert.Equal(beer, new Solver().Analyze(s)[0].Move);
        var (_, after) = Assert.Single(Rules.Apply(s, beer));
        Assert.True(after.SawActive);
        // On a live the shot already uses the saw.
        var live = Table(1, 0, [Item.Beer], [], don, Side.Player, 3);
        live.SawActive = true;
        Assert.DoesNotContain(beer, Solver.LegalMoves(live));
    }

    // Final round on the last point: a pack never heals again, and the box of four needs its place.
    private static GameState DeadPack(int live, int blank, Item[] player)
    {
        var s = Table(live, blank, player, [Item.Handcuffs], turn: Side.Player, hp: 1, maxHp: 6);
        s.SuddenDeath = true;
        s.DealerHp = 5;
        s.ItemsPerBox = 4;
        s.LoadIndex = 1;
        return s;
    }

    [Theory]
    [InlineData(1, 0, MoveKind.ShootOpponent)]
    [InlineData(0, 1, MoveKind.ShootSelf)]
    public void ADeadPackIsSmokedWhenTheNextBoxNeedsItsPlace(int live, int blank, MoveKind shot)
    {
        Item[] full = [Item.Cigarettes, Item.Beer, Item.Beer, Item.MagnifyingGlass, Item.Handcuffs];
        var s = DeadPack(live, blank, full);
        Assert.Equal(1, ReloadNormal.PacksInTheWay(s));
        var best = Recommender.Rank(s, new Solver().Analyze(s))[0].Move;
        Assert.True(best.WithSmoke);
        Assert.Contains(new Move(shot, WithSmoke: true), Solver.LegalMoves(s));

        // With room for the whole box it stays: it keeps another pack out of the box.
        var roomy = DeadPack(live, blank, full[..4]);
        Assert.Equal(0, ReloadNormal.PacksInTheWay(roomy));
        Assert.DoesNotContain(Solver.LegalMoves(roomy), m => m.WithSmoke);

        // A pack that can still heal is never in the way.
        s.PlayerHp = 4;
        Assert.Equal(0, ReloadNormal.PacksInTheWay(s));
    }

    [Theory]
    [InlineData(1, 1, true)]  // smokes first, which lifts him off his last point
    [InlineData(2, 1, true)]
    [InlineData(2, 0, true)]
    [InlineData(1, 0, false)] // never takes medicine on his last point
    public void MedicineCanBeTakenSoHeDoesntStealItAfterSmoking(int dealerHp, int packs, bool offered)
    {
        Item[] his = packs > 0 ? [Item.Adrenaline, Item.Cigarettes] : [Item.Adrenaline];
        var s = Table(2, 2, [Item.ExpiredMedicine], his, don: true, turn: Side.Player);
        s.DealerHp = dealerHp;
        Assert.Equal(offered, Solver.LegalMoves(s).Contains(new Move(MoveKind.UseItem, Item.ExpiredMedicine)));
    }

    [Fact]
    public void TheTrackerUsesTheOrderTheBridgeSends()
    {
        const string load = """{"type":"load","live":2,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{"Beer":1},"dealerItems":{"Beer":1,"MagnifyingGlass":1},"itemsPerBox":2,"loadIndex":3,""";
        GameState After(string trays)
        {
            var tracker = new KnowledgeTracker();
            tracker.Apply(BridgeJson.Parse(load + trays + "}"));
            return tracker.State;
        }
        const string trays = "\"playerTray\":[\"Beer\"],\"dealerTray\":[\"MagnifyingGlass\",\"Beer\"]";
        var s = After(trays);
        Assert.Equal(3, s.LoadIndex);
        Assert.Equal([Item.MagnifyingGlass, Item.Beer], GameState.Unpack(s.DealerOrder));
        // An item missing from a tray goes at the end.
        Assert.Equal([Item.Beer, Item.MagnifyingGlass], GameState.Unpack(After("\"playerTray\":[\"Beer\"],\"dealerTray\":[\"Beer\"]").DealerOrder));
        // An older bridge sends no trays: the usual order.
        s = After("\"cheat\":false");
        Assert.Equal([Item.Beer], GameState.Unpack(s.PlayerOrder));
        Assert.Equal([Item.MagnifyingGlass, Item.Beer], GameState.Unpack(s.DealerOrder));
    }

    /// <summary>Whatever trays come in, the ones kept hold exactly the items the counts say, and there is advice.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnyTraysGiveAdvice(bool don)
    {
        var r = new Random(4);
        int kinds = don ? GameState.ItemKinds : 5;
        for (int n = 0; n < 300; n++)
        {
            Item[] Draw() => [.. Enumerable.Range(0, r.Next(5)).Select(_ => (Item)r.Next(kinds))];
            List<Item>? Sent() => r.Next(3) == 0 ? null : [.. Draw(), .. r.Next(4) == 0 ? new[] { (Item)99 } : []];
            var s = Table(r.Next(1, 3), r.Next(1, 3), Draw(), Draw(), don, Side.Player);
            s.LayTrays(Sent(), Sent());
            foreach (var side in new[] { Side.Player, Side.Dealer })
            {
                var counts = new int[GameState.ItemKinds];
                foreach (var item in GameState.Unpack(side == Side.Player ? s.PlayerOrder : s.DealerOrder)) counts[(int)item]++;
                Assert.Equal(s.ItemsOf(side), counts);
            }
            var solver = new Solver();
            var moves = solver.Analyze(s, 20_000);
            Assert.NotEmpty(moves);
            Assert.All(moves, m => Assert.InRange(m.WinChance, 0, 1));
        }
    }

    // Healths no round of the game has, from a state file typed by hand.
    [Fact]
    public void AnyHealthGivesAScore()
    {
        foreach (bool suddenDeath in new[] { false, true })
        for (int max = 1; max <= 15; max++)
        for (int p = 1; p <= max; p++)
        for (int d = 1; d <= max; d++)
        {
            double Score(int mine, int his)
            {
                var s = new GameState { MaxHp = max, PlayerHp = mine, DealerHp = his, SuddenDeath = suddenDeath, ItemsPerBox = 4 };
                s.PlayerItems[(int)Item.Cigarettes] = s.DealerItems[(int)Item.Cigarettes] = 2;
                s.Normalize();
                return Solver.Heuristic(s);
            }
            Assert.True(Score(p, d) is > 0 and < 1);
            if (p < max) Assert.True(Score(p + 1, d) >= Score(p, d), $"{max}: {p}-{d}");
        }
    }

    [Fact]
    public void AReportedTableKeepsItsOrder()
    {
        var s = Table(2, 1, [Item.Inverter], [Item.Beer, Item.Adrenaline], don: true, turn: Side.Player);
        s.LoadIndex = 2; s.DealerCall = 1; s.DealerEarlierCall = 3; s.DealerSawCigs = true;
        var back = StateDto.Parse(System.Text.Json.JsonSerializer.Serialize(StateDto.From(s), StateDto.Options));
        Assert.Equal(s.Key(), back.Key());
        Assert.Equal((2, s.DealerOrder), (back.LoadIndex, back.DealerOrder));
    }

    // An item the game doesn't have can't be packed into the order.
    [Fact]
    public void AnUnknownItemIsLeftOut()
    {
        var s = Table(2, 2, [], [Item.Beer]);
        s.LayTrays([], [Item.Beer, (Item)99]);
        Assert.Equal([Item.Beer], GameState.Unpack(s.DealerOrder));
    }

    [Theory]
    [InlineData("\"Beer\",\"Beer\",\"Beer\",\"Beer\",\"Beer\",\"Beer\",\"Beer\",\"Beer\",\"Beer\"")]
    [InlineData("99")]
    public void ATrayTheGameCantHaveIsRefused(string tray)
    {
        string line = $$"""{"type":"load","live":2,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{},"playerTray":[],"dealerTray":[{{tray}}]}""";
        Assert.False(BridgeJson.TryParse(line, out _, out string? error));
        Assert.NotNull(error);
    }

    /// <summary>The search reuses its positions: one that ran out of time, or another table, must leave nothing behind.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AUsedSolverAnswersLikeAFreshOne(bool don)
    {
        Item[] full = don
            ? [Item.MagnifyingGlass, Item.Beer, Item.Handsaw, Item.Handcuffs, Item.Adrenaline, Item.Inverter, Item.BurnerPhone, Item.ExpiredMedicine]
            : [Item.MagnifyingGlass, Item.Beer, Item.Handsaw, Item.Handcuffs, Item.MagnifyingGlass, Item.Beer, Item.Handsaw, Item.Cigarettes];
        var used = new Solver();
        var r = new Random(9);
        for (int n = 0; n < 40; n++)
        {
            // Too big to finish in no time, so it stops halfway.
            used.Analyze(Table(4, 4, full, full, don, Side.Player, 3), timeBudgetMs: 0);
            int kinds = don ? GameState.ItemKinds : 5;
            Item[] Tray() => [.. Enumerable.Range(0, r.Next(4)).Select(_ => (Item)r.Next(kinds))];
            var s = Table(r.Next(1, 3), r.Next(1, 3), Tray(), Tray(), don, Side.Player, 2);
            var before = s.Clone();
            Assert.Equal(new Solver().Analyze(s.Clone(), depth: 4), used.Analyze(s, depth: 4));
            // Nor may the search write into the table it was given.
            Assert.Equal((before.Key(), before.PlayerOrder, before.DealerOrder), (s.Key(), s.PlayerOrder, s.DealerOrder));
            Assert.Equal(before.Known, s.Known);
        }
    }

    /// <summary>A field added to the state but not to its copy would be lost in every searched position.</summary>
    [Fact]
    public void ACopyHasEveryField()
    {
        foreach (var field in typeof(GameState).GetProperties().Where(p => p.CanWrite))
        {
            var s = new GameState();
            object value = field.PropertyType == typeof(bool) ? true
                : field.PropertyType == typeof(int) ? 1
                : field.PropertyType == typeof(uint) ? 1u
                : field.PropertyType == typeof(Side) ? Side.Dealer
                : field.PropertyType == typeof(ShellKnowledge[]) ? new[] { ShellKnowledge.Live }
                : Enumerable.Range(1, GameState.ItemKinds).ToArray();
            field.SetValue(s, value);
            Assert.Equal(value, field.GetValue(s.Clone()));
        }
    }
}
