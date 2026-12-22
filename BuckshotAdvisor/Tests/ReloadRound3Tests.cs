using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>The learned end-of-load score of normal round 3.</summary>
public class ReloadRound3Tests
{
    private static readonly int[] Healths = [1, 3, 4, 5, 6];

    private static GameState EndOfLoad(Random random, int load)
    {
        var s = new GameState
        {
            MaxHp = 6, SuddenDeath = true, ItemsPerBox = 4, LoadIndex = load, RealDealer = true,
            PlayerHp = Healths[random.Next(5)], DealerHp = Healths[random.Next(5)],
        };
        foreach (var tray in new[] { s.PlayerItems, s.DealerItems })
            for (int left = random.Next(9); left > 0; left--)
            {
                int item = random.Next(5);
                if (item != (int)Item.Cigarettes || tray[item] < 2) tray[item]++;
            }
        return s;
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2), InlineData(3), InlineData(7)]
    public void Gaining_something_never_lowers_the_score(int load)
    {
        var random = new Random(load);
        for (int i = 0; i < 20_000; i++)
        {
            var s = EndOfLoad(random, load);
            double before = ReloadNormal.Evaluate(s);
            Assert.InRange(before, 0, 1);

            int mine = s.PlayerHp, his = s.DealerHp, item = random.Next(5);
            s.PlayerHp = Healths[Math.Min(Array.IndexOf(Healths, mine) + 1, 4)];
            AssertNotLower("my health");
            s.PlayerHp = mine;
            s.DealerHp = Healths[Math.Max(Array.IndexOf(Healths, his) - 1, 0)];
            AssertNotLower("his health");
            s.DealerHp = his;
            // Past 4 items the next box no longer fits, so one more can cost a better one.
            if (s.PlayerItems.Sum() >= 4 || (item == (int)Item.Cigarettes && s.PlayerItems[item] == 2)) continue;
            s.PlayerItems[item]++;
            AssertNotLower($"{(Item)item}");

            // The tables hold single-precision numbers, hence the tiny margin.
            void AssertNotLower(string what) => Assert.True(ReloadNormal.Evaluate(s) >= before - 1e-6, what);
        }
    }

    [Fact]
    public void Useless_packs_that_block_the_next_box_lower_the_score()
    {
        // The wire is cut, so the two packs do nothing but fill the tray.
        var s = new GameState
        {
            MaxHp = 6, SuddenDeath = true, ItemsPerBox = 4, LoadIndex = 2, RealDealer = true, PlayerHp = 1, DealerHp = 3,
        };
        s.PlayerItems[(int)Item.Beer] = 4;
        s.PlayerItems[(int)Item.Handsaw] = 2;
        double without = ReloadNormal.Evaluate(s);
        s.PlayerItems[(int)Item.Cigarettes] = 2;
        Assert.True(ReloadNormal.Evaluate(s) < without - 0.1);
    }

    [Fact]
    public void Two_health_counts_as_one_because_the_wire_is_cut()
    {
        var s = EndOfLoad(new Random(1), 2);
        s.PlayerHp = 1;
        double one = ReloadNormal.Evaluate(s);
        s.PlayerHp = 2;
        Assert.Equal(one, ReloadNormal.Evaluate(s));
    }
}
