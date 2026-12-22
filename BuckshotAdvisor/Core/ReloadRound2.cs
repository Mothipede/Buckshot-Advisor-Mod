using System.IO.Compression;
using System.Numerics;

namespace BuckshotAdvisor.Core;

/// <summary>
/// Scores the end of a load in normal round 2: log-odds = a value for the player's tray + a value for the
/// dealer's tray + how the two trays work together, all depending on both healths. A small network per side
/// and next load gives each tray its value and <see cref="Pairings"/> further numbers; the products of the
/// two sides' numbers are what the trays do to each other.
///
/// Learned backwards, last load first: from 900,000 to 1,800,000 positions per load, deal one random box and
/// shell order, let the solver play the load with the already learned score at its end, and fit the results.
/// Gaining health, gaining an item or the dealer losing health never lowers the score: checked for every
/// pair of trays. The numbers are in ReloadRound2Weights.cs.
/// </summary>
internal static partial class ReloadRound2
{
    private const int Loads = 4, MaxHp = 4, Healths = MaxHp * MaxHp;
    private const int Pairings = 4, Outputs = 1 + Pairings;
    // Inputs, each 0 or 1: "at least n" of each item (cigarettes stop at 2), of all items, and of both healths.
    private const int Inputs = 8 + 2 + 8 + 8 + 8 + 8 + 2 * (MaxHp - 1), Hidden = 48;
    private const int SideWeights = (Inputs + 1) * Hidden + (Hidden + 1) * Hidden + (Hidden + 1) * Outputs;

    private static readonly Lazy<float[]> Weights = new(Unpack);

    // Each side's numbers for every tray and pair of healths, by next load (1 to 4): the player's trays first.
    private static readonly Lazy<float[]>[] Tables =
        Enumerable.Range(0, Loads).Select(i => new Lazy<float[]>(() => Build(i))).ToArray();

    /// <summary>Builds every lookup table now, instead of in the middle of the first advice that needs it.</summary>
    public static void WarmUp()
    {
        foreach (var table in Tables) _ = table.Value;
    }

    /// <summary>Log-odds that the player wins the round, given both trays' places in the list of trays.</summary>
    public static double LogOdds(int next, int playerTray, int dealerTray, int trays, int playerHp, int dealerHp)
    {
        var table = Tables[next - 1].Value;
        int health = (playerHp - 1) * MaxHp + dealerHp - 1;
        int p = (playerTray * Healths + health) * Outputs, d = ((trays + dealerTray) * Healths + health) * Outputs;
        double sum = (double)table[p] + table[d];
        for (int i = 1; i < Outputs; i++) sum += (double)table[p + i] * table[d + i];
        return sum;
    }

    private static float[] Unpack()
    {
        using var packed = new MemoryStream(Convert.FromBase64String(PackedWeights));
        using var inflate = new DeflateStream(packed, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        var bytes = raw.ToArray();
        var w = new float[bytes.Length / 2];
        for (int i = 0; i < w.Length; i++) w[i] = (float)BitConverter.ToHalf(bytes, 2 * i);
        return w;
    }

    private static float[] Build(int load)
    {
        var trays = ReloadNormal.Trays;
        var table = new float[2 * trays.Length * Healths * Outputs];
        Span<float> input = stackalloc float[Inputs], first = stackalloc float[Hidden], second = stackalloc float[Hidden];
        for (int side = 0; side < 2; side++)
        {
            var w = Weights.Value.AsSpan((2 * load + side) * SideWeights, SideWeights);
            for (int t = 0; t < trays.Length; t++)
            for (int health = 0; health < Healths; health++)
            {
                int playerHp = health / MaxHp + 1, dealerHp = health % MaxHp + 1, at = 0;
                foreach (var (count, most) in new[] { (trays[t][0], 8), (trays[t][1], 2), (trays[t][2], 8), (trays[t][3], 8), (trays[t][4], 8), (trays[t].Sum(), 8) })
                    for (int n = 1; n <= most; n++) input[at++] = count >= n ? 1 : 0;
                // The tray's owner first.
                for (int n = 2; n <= MaxHp; n++) input[at++] = (side == 0 ? playerHp : dealerHp) >= n ? 1 : 0;
                for (int n = 2; n <= MaxHp; n++) input[at++] = (side == 0 ? dealerHp : playerHp) >= n ? 1 : 0;

                var rest = Layer(w, input, first, bend: true);
                rest = Layer(rest, first, second, bend: true);
                Layer(rest, second, table.AsSpan(((side * trays.Length + t) * Healths + health) * Outputs, Outputs), bend: false);
            }
        }
        return table;
    }

    // One layer: its weights row by row, then its offsets. Returns the weights of the layers after it.
    private static ReadOnlySpan<float> Layer(ReadOnlySpan<float> w, ReadOnlySpan<float> from, Span<float> to, bool bend)
    {
        var offsets = w[(from.Length * to.Length)..];
        for (int i = 0; i < to.Length; i++)
        {
            var row = w.Slice(i * from.Length, from.Length);
            float sum = offsets[i];
            int k = 0;
            for (; k <= from.Length - Vector<float>.Count; k += Vector<float>.Count)
                sum += Vector.Dot(new Vector<float>(row[k..]), new Vector<float>(from[k..]));
            for (; k < from.Length; k++) sum += row[k] * from[k];
            to[i] = bend ? sum / (1 + MathF.Exp(-sum)) : sum;
        }
        return offsets[to.Length..];
    }
}
