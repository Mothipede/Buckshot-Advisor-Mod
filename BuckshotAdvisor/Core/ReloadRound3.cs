using System.Numerics;
using System.Runtime.CompilerServices;

namespace BuckshotAdvisor.Core;

/// <summary>
/// Scores the end of a load in normal round 3, one score per next load. Unlike round 2's, it lets the two
/// trays work together: what an item is worth can depend on what the other side holds.
///
/// log-odds = value(player's tray) + value(dealer's tray) + 6 products of a player's and a dealer's number,
/// where all of a tray's numbers depend on both healths. A small network per side and load gives those
/// numbers. They are worked out once for every tray, so a score is still only a table lookup.
///
/// The player opens the next load, so he can smoke before anything happens. His tray is therefore looked up
/// at the health he smokes up to, with the packs he has left; which packs he smoked is kept, because they
/// still take up places when the next box is dealt.
/// It was learned like round 2's (<see cref="ReloadNormal"/>). Gaining health or the dealer losing health
/// never lowers it, and neither does gaining an item while the next box of 4 still fits on the tray.
/// Past 4 items it can: every item kept then takes the place of a new one.
/// The numbers are in ReloadRound3Weights.cs.
/// </summary>
public static partial class ReloadNormal
{
    // Numbers per tray (its value, then the 6 to multiply), and the width of the network's two layers.
    private const int Numbers = 7, Width = 48;
    // The player's packs, on the end of the load: 0 to 2 when he smokes none, or one of these.
    private const int SmokesOne = 3, SmokesTwo = 4, SmokesOneKeepsOne = 5;
    // Packs on the tray and packs left after smoking, for each of those six.
    private static readonly int[] PacksHeld = [0, 1, 2, 1, 2, 2], PacksLeft = [0, 1, 2, 0, 0, 1];
    // Healths in round 3 are 1, 3, 4, 5 and 6 (2 cuts the wire, which leaves 1), numbered 0 to 4.
    private const int Round3MaxHp = 6, Healths = 5, HealthPairs = Healths * Healths;
    // What the network sees of a tray: each item's count (0 to 8; packs as above), and how many are left.
    private const int Counts3 = (Kinds + 1) * 9;
    // One side's weights: tray to layer 1, per health pair a gain and a shift for layer 1 and a shift for
    // layer 2, layer 1 to 2, layer 2 to the numbers, and per health pair a direct value of each count.
    private const int Gain = Counts3 * Width, Shift1 = Gain + HealthPairs * Width, Shift2 = Shift1 + HealthPairs * Width,
                      Layer2 = Shift2 + HealthPairs * Width, Output = Layer2 + Width * Width, Direct = Output + Width * Numbers,
                      Round3SideWeights = Direct + HealthPairs * Counts3;

    // Every tray normal mode can deal, with the packs as above, and the way back from its code.
    private static readonly int[][] Round3Trays = AllRound3Trays();
    private static readonly short[] Round3TrayId = IndexRound3();

    private static int[][] AllRound3Trays() =>
        [.. from tray in Trays from packs in Enumerable.Range(0, PacksHeld.Length)
            where PacksHeld[packs] == tray[(int)Item.Cigarettes]
            select new[] { tray[0], packs, tray[2], tray[3], tray[4] }];

    private static int Round3Code(int[] items, int packs) =>
        (((Math.Min(items[0], 8) * PacksHeld.Length + packs) * 9 + Math.Min(items[2], 8)) * 9
         + Math.Min(items[3], 8)) * 9 + Math.Min(items[4], 8);

    private static short[] IndexRound3()
    {
        var id = new short[9 * PacksHeld.Length * 9 * 9 * 9];
        for (int i = 0; i < Round3Trays.Length; i++) id[Round3Code(Round3Trays[i], Round3Trays[i][1])] = (short)i;
        return id;
    }

    private static readonly Lazy<short[]> Round3Weights = new(() =>
    {
        var bytes = Unpack(PackedRound3Weights);
        var w = new short[bytes.Length / 2];
        for (int i = 0; i < w.Length; i++) w[i] = (short)(bytes[2 * i] | bytes[2 * i + 1] << 8);
        return w;
    });

    // One table per next load, built the first time it is needed.
    private static readonly Lazy<float[]>[] Round3Tables =
        Enumerable.Range(0, LastLoad).Select(i => new Lazy<float[]>(() => BuildRound3(i))).ToArray();

    private static int Round3Slot(int side, int pair, int tray) => ((pair * 2 + side) * Round3Trays.Length + tray) * Numbers;

    private static double EvaluateRound3(GameState s, int next, int p, int d)
    {
        var table = Round3Tables[next - 1].Value;
        int packs = Math.Min(s.PlayerItems[(int)Item.Cigarettes], MaxCigarettes), hisPacks = Math.Min(s.DealerItems[(int)Item.Cigarettes], MaxCigarettes);
        // With the wire cut (1 health) smoking does nothing.
        int smokes = p == 1 ? 0 : Math.Min(packs, Math.Min(s.MaxHp, Round3MaxHp) - p);
        if (smokes > 0) packs = smokes == 2 ? SmokesTwo : packs == 2 ? SmokesOneKeepsOne : SmokesOne;
        int pair = Math.Max(p + smokes - 2, 0) * Healths + Math.Max(d - 2, 0);
        int mine = Round3Slot(0, pair, Round3TrayId[Round3Code(s.PlayerItems, packs)]),
            his = Round3Slot(1, pair, Round3TrayId[Round3Code(s.DealerItems, hisPacks)]);
        double logOdds = table[mine] + table[his];
        for (int i = 1; i < Numbers; i++) logOdds += table[mine + i] * table[his + i];
        return Chance(logOdds);
    }

    // Runs the network for every tray at every pair of healths, on both sides.
    // Compiled in full at once: vector code isn't in the shipped build's ready-made code, and would run slowly at first.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static float[] BuildRound3(int load)
    {
        var table = new float[2 * HealthPairs * Round3Trays.Length * Numbers];
        var packed = Round3Weights.Value;
        var w = new float[Round3SideWeights];
        float[] sum = new float[Width], hidden = new float[Width];
        for (int side = 0; side < 2; side++)
        {
            int start = (load * 2 + side) * Round3SideWeights;
            for (int i = 0; i < w.Length; i++) w[i] = (float)(packed[start + i] / Round3WeightScale);
            for (int t = 0; t < Round3Trays.Length; t++)
            {
                var tray = Round3Trays[t];
                int packs = tray[(int)Item.Cigarettes];
                // The dealer's packs are never counted as smoked.
                if (side == 1 && packs > MaxCigarettes) continue;
                // The rows of this tray's counts and total.
                int[] rows = [.. tray.Select((count, item) => item * 9 + count), Kinds * 9 + tray.Sum() - packs + PacksLeft[packs]];
                Array.Clear(sum);
                foreach (int row in rows) AddTimes(sum, 1, w.AsSpan(row * Width, Width));
                for (int pair = 0; pair < HealthPairs; pair++)
                {
                    int at = pair * Width;
                    w.AsSpan(Shift2 + at, Width).CopyTo(hidden);
                    for (int i = 0; i < Width; i++)
                    {
                        float x = sum[i] * w[Gain + at + i] + w[Shift1 + at + i];
                        if (x > 0) AddTimes(hidden, x, w.AsSpan(Layer2 + i * Width, Width));
                    }
                    var numbers = table.AsSpan(Round3Slot(side, pair, t), Numbers);
                    for (int i = 0; i < Width; i++)
                        if (hidden[i] > 0) AddTimes(numbers, hidden[i], w.AsSpan(Output + i * Numbers, Numbers));
                    foreach (int row in rows) numbers[0] += w[Direct + pair * Counts3 + row];
                }
            }
        }
        return table;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AddTimes(Span<float> to, float times, ReadOnlySpan<float> from)
    {
        int i = 0;
        for (; i <= to.Length - Vector<float>.Count; i += Vector<float>.Count)
            (new Vector<float>(to[i..]) + times * new Vector<float>(from[i..])).CopyTo(to[i..]);
        for (; i < to.Length; i++) to[i] += times * from[i];
    }
}
