namespace BuckshotAdvisor.Core;

/// <summary>
/// What the items left on the table are worth after the last round of a double or nothing run
/// (<see cref="GameState.ItemsCarryOver"/>). Doubling again keeps them for the next run's first round, and
/// after that round the game clears the table, so looking one round ahead covers everything they can do.
///
/// Both scores are sums of log-odds like <see cref="ReloadDon"/>'s: a base, a worth for each item a side holds and
/// one for how full each tray is. <see cref="NextRound"/> was learned from 11,336 pairs of trays, each searched
/// in the first load of 12 next rounds; <see cref="AtLoadEnd"/> from what was left after 3,600 loads of simulated
/// last rounds that were won.
/// </summary>
public static class KeptItems
{
    /// <summary>
    /// How much the next round counts, from 0 (only this round) to 1 (as much as this one, for a player who always
    /// doubles). Halfway keeps nearly all of the gain at about half the cost for a player who cashes out: the first
    /// items saved are nearly free, only the last ones are bought with risk in this round.
    /// </summary>
    public const double Strength = 0.5;

    // Most of each item a side can hold in double or nothing, in the order of Item.
    private static readonly int[] Limits = [3, 1, 2, 3, 1, 1, 8, 2, 1];
    private const int Kinds = GameState.ItemKinds, Counts = 9;

    // Thousandths of log-odds: the worth of holding 1, 2, ... of each item (the player's nine, then the dealer's
    // nine), and of 0, 1, ... 8 items on a tray (the player's, then the dealer's).
    private sealed class Score(int start, int[] items, int[] tray)
    {
        private readonly int[] _worth = Spread(items);

        public double Of(GameState s, int extra = 0)
        {
            int odds = start + extra, yours = 0, his = 0;
            for (int i = 0; i < Kinds; i++)
            {
                int you = Math.Min(s.PlayerItems[i], Counts - 1), he = Math.Min(s.DealerItems[i], Counts - 1);
                odds += _worth[i * Counts + you] + _worth[(Kinds + i) * Counts + he];
                yours += you; his += he;
            }
            odds += tray[Math.Min(yours, 8)] + tray[Counts + Math.Min(his, 8)];
            return 1 / (1 + Math.Exp(-odds / 1000.0));
        }

        // Laid out for lookup, [side and item * Counts + count]. Counts past the limit are worth what the limit is.
        private static int[] Spread(int[] items)
        {
            var worth = new int[2 * Kinds * Counts];
            int next = 0;
            for (int item = 0; item < 2 * Kinds; item++)
            for (int count = 1; count < Counts; count++)
                worth[item * Counts + count] = count <= Limits[item % Kinds] ? items[next++] : worth[item * Counts + count - 1];
            return worth;
        }
    }

    private static readonly Score Next = new(2882,
        [
            543, 808, 1105, 241, 271, 519, 535, 396, 249, 723, 360, 199, 64, -118, -254, -639, -768, -774, -772, 1445, 2159, 112,
            -222, -325, -456, -170, 60, 91, -725, -970, -998, -447, -128, -176, -139, -112, 108, 59, 62, 62, 65, -163, -273, -39,
        ],
        [-334, -206, -55, 170, 332, 374, 239, -94, -432,
         219, 90, -23, -135, -182, -166, -107, 73, 226]);

    private static readonly Score Later = new(3423,
        [
            237, 342, 369, 69, 40, 366, 67, -29, 80, 205, 133, -38, -232, -303, -318, -316, -316, -312, -307, 520, 820, 47,
            -67, -107, -125, -99, 99, 288, -338, -579, -358, -265, -115, -13, 20, 231, 322, 349, 349, 346, 343, -152, -208, -43,
        ],
        [-336, -166, 51, 168, 269, 186, 52, -68, -151,
         42, -27, -95, -94, -26, -2, -13, 17, 203]);

    // Added to Later: a line for each player health from 1, a column for each dealer health from 1.
    private static readonly int[] LaterHealth =
    [
        -214, -365, 0, 0,
        40, -151, 0, 0,
        0, 0, 0, 0,
        0, 0, 0, 0, // max health 2
        17, -422, -257, 0,
        47, -83, -152, 0,
        175, 78, 274, 0,
        0, 0, 0, 0, // max health 3
        -110, -173, -750, -416,
        176, -25, -172, -226,
        388, 328, 247, -19,
        541, 544, 553, 229, // max health 4
    ];

    /// <summary>Chance to win the next round when it starts with the items on the table now.</summary>
    public static double NextRound(GameState s) => Next.Of(s);

    /// <summary>What <see cref="NextRound"/> will be on average once this round is won, as things stand at the end of a load.</summary>
    public static double AtLoadEnd(GameState s)
    {
        int max = Math.Clamp(s.MaxHp, 2, 4);
        int cell = (max - 2) * 16 + (Math.Clamp(s.PlayerHp, 1, max) - 1) * 4 + Math.Clamp(s.DealerHp, 1, max) - 1;
        return Later.Of(s, LaterHealth[cell]);
    }

    /// <summary>What a won round counts for, given the chance to win the next one.</summary>
    public static double Weigh(double nextRound) => 1 - Strength + Strength * nextRound;
}
