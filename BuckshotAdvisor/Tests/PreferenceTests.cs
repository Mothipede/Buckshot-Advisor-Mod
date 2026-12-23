using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>
/// The advice's preferences (what goes first when moves come to about the same, and how it is worded) sit
/// on top of the brain: whichever brain gave the win chances, they order and word the moves the same.
/// </summary>
public class PreferenceTests
{
    private static readonly int[] NormalLimits = [8, 2, 8, 8, 8, 0, 0, 0, 0], DonLimits = [3, 1, 2, 3, 1, 1, 8, 2, 1];

    // Kinds of round: normal rounds 2 and 3, double or nothing.
    public static TheoryData<int> Rounds() => new() { 2, 3, 4 };

    // A random table with the new brain on, some shells seen.
    private static GameState Table(Random r, int round, int maxShells = 5)
    {
        int max = round == 2 ? 4 : round == 3 ? 6 : r.Next(2, 5);
        int live = r.Next(0, 4), blank = r.Next(live == 0 ? 1 : 0, Math.Max(1, maxShells - live) + 1);
        var s = new GameState
        {
            Live = live, Blank = blank, Known = new ShellKnowledge[live + blank], MaxHp = max,
            PlayerHp = r.Next(1, max + 1), DealerHp = r.Next(1, max + 1),
            DoubleOrNothing = round == 4, SuddenDeath = round == 3, LoadIndex = r.Next(5), ItemsPerBox = round == 3 ? 4 : 2,
            DealerCuffed = r.Next(6) == 0, SawActive = r.Next(12) == 0,
        };
        // What the player has seen has to fit the counts.
        var order = Enumerable.Range(0, live + blank).Select(i => i < live).ToArray();
        r.Shuffle(order);
        for (int i = 0; i < order.Length; i++)
            if (r.Next(i == 0 ? 3 : 5) == 0) s.Known[i] = order[i] ? ShellKnowledge.Live : ShellKnowledge.Blank;
        var trays = new[] { Tray(), Tray() };
        foreach (var i in trays[0]) s.PlayerItems[(int)i]++;
        foreach (var i in trays[1]) s.DealerItems[(int)i]++;
        s.LayTrays(trays[0], trays[1]);
        s.Normalize();
        return s;

        List<Item> Tray()
        {
            var limits = round == 4 ? DonLimits : NormalLimits;
            var tray = new List<Item>();
            for (int n = r.Next(5); n > 0; n--)
            {
                var item = (Item)r.Next(GameState.ItemKinds);
                if (tray.Count(i => i == item) < limits[(int)item]) tray.Add(item);
            }
            return tray;
        }
    }

    private static GameState OnTheOldBrain(GameState s)
    {
        var old = s.Clone();
        old.LayTrays(null, null);
        Assert.False(old.RealDealer);
        return old;
    }

    private static bool Uses(Move m, Item item) => m.Kind == MoveKind.UseItem && m.Item == item;

    /// <summary>The same win chances, near ties and sure wins included, come out in the same order on both brains.</summary>
    [Theory, MemberData(nameof(Rounds))]
    public void TheSameChancesGetTheSameOrderAndWordsOnBothBrains(int round)
    {
        var r = new Random(round);
        for (int n = 0; n < 1500; n++)
        {
            var s = Table(r, round);
            // Any chances, most of them close together, so every near-tie rule gets its turn.
            double top = r.Next(4) == 0 ? 1 : 0.3 + 0.6 * r.NextDouble(), spread = r.Next(3) switch { 0 => 0.004, 1 => 0.02, _ => 0.2 };
            var moves = Solver.LegalMoves(s, forceObvious: false)
                .Select(m => new MoveValue(m, r.Next(4) == 0 ? top : top - spread * r.NextDouble()))
                .OrderByDescending(m => m.WinChance).ToList();
            var old = OnTheOldBrain(s);
            var pressed = Solver.PreferPressOnNearTies(s, moves);
            Assert.Equal(Solver.PreferPressOnNearTies(old, moves), pressed);
            moves = pressed;

            var mine = Recommender.Rank(s, moves);
            Assert.Equal(Recommender.Rank(old, moves), mine);
            Assert.Equal(Recommender.BeerOrInverterTie(old, mine), Recommender.BeerOrInverterTie(s, mine));
            // What follows a steal is a search of its own, so its words may differ.
            var plain = moves.Where(m => m.Move.Item != Item.Adrenaline).ToList();
            Assert.Equal(Advice.From(old, plain, 1, true).Options, Advice.From(s, plain, 1, true).Options);
        }
    }

    /// <summary>The preferences hold on the new brain's own numbers.</summary>
    [Theory, MemberData(nameof(Rounds))]
    public void TheNewBrainsAdviceKeepsEveryPreference(int round)
    {
        var r = new Random(10 + round);
        int smoked = 0, medicine = 0, looked = 0, either = 0, cuffed = 0, finished = 0;
        for (int n = 0; n < 2500; n++)
        {
            var s = Table(r, round, maxShells: 3);
            var solver = new Solver();
            var moves = solver.Analyze(s.Clone(), 20_000);
            var ranked = Recommender.Rank(s, moves);
            var advice = Advice.From(s, moves, solver);
            double best = moves.Max(m => m.WinChance), chance = s.ChanceCurrentLive();
            var top = ranked[0].Move;
            if (Odds.IsSureLoss(best)) continue; // lost whatever you do
            bool sure = Odds.IsSureWin(best);
            MoveValue? Find(Func<Move, bool> wanted) => ranked.Where(m => wanted(m.Move)).Select(m => (MoveValue?)m).FirstOrDefault();
            bool Near(MoveValue? m, double margin = Recommender.NearTie) => m is { } v && v.WinChance >= best - margin;

            // 1. Cigarettes that heal go first on a near tie.
            bool smoke = Rules.IsUseful(s, Item.Cigarettes) && Near(Find(m => Uses(m, Item.Cigarettes)));
            if (smoke) { smoked++; Assert.True(Uses(top, Item.Cigarettes), Say()); continue; }

            // 2. Medicine on the last point goes before the rest when nothing is worth more.
            static bool Medicine(Move m) => Uses(m, Item.ExpiredMedicine) || m.Stolen == Item.ExpiredMedicine;
            if (!sure && s.PlayerHp == 1 && Rules.IsUseful(s, Item.ExpiredMedicine) && Near(Find(Medicine), Odds.Sure))
            {
                medicine++;
                Assert.True(Medicine(top), Say());
                continue;
            }

            // 3. Then the magnifying glass, then the phone, when there is something to see.
            bool Look(Item i) => Rules.IsUseful(s, i) && Near(Find(m => Uses(m, i)), Recommender.LookMargin);
            if (!sure && Look(Item.MagnifyingGlass)) { looked++; Assert.True(Uses(top, Item.MagnifyingGlass), Say()); continue; }
            if (!sure && Look(Item.BurnerPhone)) { looked++; Assert.True(Uses(top, Item.BurnerPhone), Say()); continue; }

            // 4. A dealer on his last point is shot at rather than waited on.
            if (!sure && s.DealerHp == 1 && chance > 0 && Near(Find(m => m.Kind == MoveKind.ShootOpponent)))
            {
                finished++;
                Assert.NotEqual(MoveKind.ShootSelf, top.Kind);
            }

            // 5. Spare cuffs go on the shot (a shell you know keeps the plain shot when that scores higher).
            if (!sure && chance is > 0 and < 1 && s.PlayerItems[(int)Item.Handcuffs] >= 2 && top.Kind != MoveKind.UseItem && !top.WithCuffs)
            {
                cuffed++;
                Assert.False(Near(Find(m => m == top with { WithCuffs = true })), Say());
            }

            // 6. A known blank: on the last shell, or with a dealer who skips his turn, it doesn't matter who is shot.
            if (chance == 0 && s.Remaining == 1 && top.Kind != MoveKind.UseItem)
            {
                either++;
                Assert.Equal(Advice.EitherShot, advice.Best!.Move);
            }
            // A blank at him never beats one at yourself on an equal score.
            if (chance == 0 && top is { Kind: MoveKind.ShootOpponent, IsPlain: true } && Find(m => m == new Move(MoveKind.ShootSelf)) is { } self)
                Assert.True(self.WinChance < ranked[0].WinChance - Odds.Sure || s.DealerCuffed, Say());

            // 7. Item advice always shows what shooting would give.
            if (top.Kind == MoveKind.UseItem && ranked.Any(m => m.Move.Kind != MoveKind.UseItem))
                Assert.Contains(ranked.Take(Recommender.BestShotSlot + 1), m => m.Move.Kind != MoveKind.UseItem);

            string Say() => $"{System.Text.Json.JsonSerializer.Serialize(StateDto.From(s), StateDto.Options)}\n{string.Join("\n", ranked)}";
        }
        // Every rule came up.
        Assert.True(smoked > 50 && looked > 20 && either > 20 && finished > 20 && (cuffed > 0 || round == 4) && (medicine > 5 || round != 4), $"{smoked} {medicine} {looked} {either} {cuffed} {finished}");
    }
}
