using System.IO.Compression;

namespace BuckshotAdvisor.Core;

/// <summary>
/// Scores the end of a load in a normal match: the chance the player wins the round from here, before
/// each side takes its next box and the player opens the next load.
///
/// Normal rounds always deal the same loads, so the next one is known exactly (<see cref="Loads"/>).
/// Round 1 has no items and is solved exactly. Rounds 2 and 3 have learned scores of their own:
/// <see cref="ReloadRound2"/>, and the other half of this class in ReloadRound3.cs.
///
/// Both were learned backwards, last load first: deal one random box and shell order, let the solver play the
/// load with the already learned score at its end, and fit the results.
/// </summary>
public static partial class ReloadNormal
{
    /// <summary>Live and blank shells of each load, by round; the last load repeats.</summary>
    public static readonly (int Live, int Blank)[][] Loads =
    [
        [(1, 2), (3, 2), (3, 2), (3, 3), (5, 2)],
        [(1, 1), (2, 2), (3, 2), (3, 3), (5, 2)],
        [(1, 2), (4, 4), (3, 2), (4, 2), (5, 3)],
    ];

    private const int LastLoad = 4;
    // Normal mode deals five kinds of item (the first five of Item), at most 2 of them cigarettes, 8 a side.
    private const int Kinds = 5, MaxCigarettes = 2;

    /// <summary>
    /// The round this position belongs to (0 to 2), or -1 when this score doesn't cover it: double or
    /// nothing, or a health total normal rounds don't have.
    /// </summary>
    public static int RoundOf(GameState s) => s.DoubleOrNothing ? -1 : s.SuddenDeath ? 2 : s.MaxHp switch
    {
        2 => 0,
        4 => 1,
        _ => -1,
    };

    /// <summary>
    /// Final round, player on the last point: cigarettes never heal again. Counts the packs that keep an item of
    /// the next box from fitting. A pack that leaves room for the whole box does no harm: the game deals at most
    /// two, so holding it even keeps another one out of the box.
    /// </summary>
    public static int PacksInTheWay(GameState s)
    {
        int packs = s.PlayerItems[(int)Item.Cigarettes];
        return packs > 0 && s.CannotHeal(Side.Player) ? Math.Min(ItemsInTheWay(s), packs) : 0;
    }

    /// <summary>
    /// Final round: how many items of the next box won't fit on the player's tray as it is now. Only counted there,
    /// because the box is known (4) and the score knows what a full tray costs.
    /// </summary>
    public static int ItemsInTheWay(GameState s) =>
        RoundOf(s) == 2 ? Math.Max(0, s.PlayerItems.Sum() + s.ItemsPerBox - GameState.Slots) : 0;

    /// <summary>Chance the player wins the round from the end of load <see cref="GameState.LoadIndex"/>.</summary>
    public static double Evaluate(GameState s)
    {
        if (s.PlayerHp <= 0) return 0;
        if (s.DealerHp <= 0) return 1;
        int round = RoundOf(s);
        // Only a hand-written state file has such a health total. The score for double or nothing takes any of them.
        if (round < 0) return ReloadDon.Evaluate(s);

        int next = Math.Clamp(s.LoadIndex + 1, 1, LastLoad);
        int p = Math.Min(s.PlayerHp, s.MaxHp), d = Math.Min(s.DealerHp, s.MaxHp);
        if (round == 0) return NoItems.Value[next][p, d];

        if (round == 1) return Chance(ReloadRound2.LogOdds(next, TrayId[Code(s.PlayerItems)], TrayId[Code(s.DealerItems)], p, d));

        // Final round: 2 health means the wire is cut, which leaves 1.
        return EvaluateRound3(s, next, p == 2 ? 1 : Math.Min(p, Round3MaxHp), d == 2 ? 1 : Math.Min(d, Round3MaxHp));
    }

    private static double Chance(double logOdds) => 1 / (1 + Math.Exp(-logOdds));

    // ---- round 1: exact ----

    // Win chances at the start of each load, [load][player health, dealer health].
    private static readonly Lazy<double[][,]> NoItems = new(SolveNoItems);

    private static double[][,] SolveNoItems()
    {
        const int max = 2;
        var start = new double[LastLoad + 1][,];
        for (int load = LastLoad; load >= 0; load--)
        {
            var table = start[load] = new double[max + 1, max + 1];
            // The last load repeats. Every load fires a live, so the healths it ends on are already solved.
            var after = start[Math.Min(load + 1, LastLoad)];
            var (live, blank) = Loads[0][load];
            for (int total = 2; total <= 2 * max; total++)
            for (int p = Math.Max(1, total - max); p <= Math.Min(max, total - 1); p++)
                table[p, total - p] = Play(live, blank, p, total - p, true);

            double Play(int l, int b, int p, int d, bool playerTurn)
            {
                if (p <= 0) return 0;
                if (d <= 0) return 1;
                if (l + b == 0) return after[p, d];
                double atPlayer = Shot(true), atDealer = Shot(false);
                if (playerTurn) return Math.Max(atPlayer, atDealer);
                // The dealer knows the last shell and flips a coin on any other.
                if (l + b == 1) return l == 1 ? atPlayer : atDealer;
                return (atPlayer + atDealer) / 2;

                double Shot(bool hitsPlayer)
                {
                    double chance = (double)l / (l + b), sum = 0;
                    if (l > 0) sum += chance * Play(l - 1, b, hitsPlayer ? p - 1 : p, hitsPlayer ? d : d - 1, !playerTurn);
                    // A blank at yourself keeps the turn.
                    if (b > 0) sum += (1 - chance) * Play(l, b - 1, p, d, hitsPlayer == playerTurn ? playerTurn : !playerTurn);
                    return sum;
                }
            }
        }
        return start;
    }

    // ---- rounds 2 and 3: learned ----

    // Every tray normal mode can deal, and the way back from a tray's code to its place in the list.
    internal static readonly int[][] Trays = AllTrays();
    private static readonly short[] TrayId = Index(Trays);

    private static int[][] AllTrays()
    {
        const int n = GameState.Slots;
        var list = new List<int[]>();
        for (int a = 0; a <= n; a++)
        for (int b = 0; b <= MaxCigarettes; b++)
        for (int c = 0; c <= n; c++)
        for (int d = 0; d <= n; d++)
        for (int e = 0; e <= n; e++)
            if (a + b + c + d + e <= n) list.Add([a, b, c, d, e]);
        return [.. list];
    }

    private static short[] Index(int[][] trays)
    {
        var id = new short[9 * 3 * 9 * 9 * 9];
        for (int i = 0; i < trays.Length; i++) id[Code(trays[i])] = (short)i;
        return id;
    }

    private static int Code(int[] items) =>
        (((Math.Min(items[0], 8) * 3 + Math.Min(items[1], MaxCigarettes)) * 9 + Math.Min(items[2], 8)) * 9
         + Math.Min(items[3], 8)) * 9 + Math.Min(items[4], 8);

    /// <summary>Builds every lookup table now, instead of in the middle of the first advice that needs it.</summary>
    public static void WarmUp()
    {
        _ = NoItems.Value;
        ReloadRound2.WarmUp();
        foreach (var table in Round3Tables) _ = table.Value;
    }

    /// <summary>The bytes of a learned table, which the source holds compressed and as text.</summary>
    internal static byte[] Unpack(string weights)
    {
        using var packed = new MemoryStream(Convert.FromBase64String(weights));
        using var inflate = new DeflateStream(packed, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        return raw.ToArray();
    }
}
