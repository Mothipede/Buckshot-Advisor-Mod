using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace BuckshotAdvisor.Core;

/// <summary>
/// Scores a double or nothing position at the end of a load (or past the search horizon): the chance the
/// player wins the round from there, moving first in the next load.
///
/// The score adds up two parts, both in log-odds. The first is a sum of worths: a base for the two healths
/// and the round's max health, a worth for each item a side holds, a worth for every two kinds of item on the
/// table together (a saw is better next to a magnifying glass) and one for how full each tray is. The worths
/// of single items depend on the healths and on how many copies there are, so a saw counts for less against a
/// dealer on his last point and a second magnifying glass for less than the first.
/// The numbers were learned from simulated rounds against the game's own dealer, first from what the search
/// expects of the next load, then corrected with rounds played to their end.
///
/// The second part is a small network with one hidden layer, for what a sum of worths misses. Every count of
/// every item on either side has a row of numbers, and so has every pair of healths with the round's max
/// health. The rows of a position are added up, the negative sums are dropped, and a weighted sum of the rest
/// gives log-odds. It was learned together with the weight of the first part, from what the search expects of
/// the next load averaged over many random boxes. Its numbers are in ReloadDonWeights.cs.
///
/// The learning kept two rules: one more item for the player doesn't lower the player's chance, and neither
/// does one more point of health or one less for the dealer. About 1 in 50,000 random gains still does, by
/// less than a point. A dealer's item can be good for the player: he racks shells away with his beer, and it
/// takes up a place on his tray.
/// </summary>
public static partial class ReloadDon
{
    // Counts 0..8 of nine items for two sides.
    private const int Kinds = GameState.ItemKinds, Counts = 9, Row = 2 * Kinds * Counts;

    // Max health, player health, dealer health, base, then the worth of holding 1, 2, ... of each item: the
    // player's nine items, then the dealer's nine. Thousandths of log-odds.
    private static readonly int[][] Learned =
    [
        [2, 1, 1, 2234, 1656, 2154, 2251, 590, 328, 724, 39, 93, 176, 939, 479, 451, 505, 563, 618, 672, 723, 736, 727, 1389, 1800, 215, 158, 222, 253, 52, 42, 68, 140, 261, 344, 102, 118, 114, 128, 154, 218, 327, 339, 347, 353, 103, 144, 31],
        [2, 1, 2, 1116, 715, 1180, 1320, 622, 265, 680, 803, 895, 952, 687, 387, 294, 353, 409, 463, 517, 563, 585, 570, 1219, 1665, 218, 130, 219, 245, 19, 16, 29, 116, 248, 341, 126, 92, 119, 135, 150, 221, 319, 334, 343, 349, 99, 139, 28],
        [2, 2, 1, 2925, 1773, 2273, 2398, 557, 345, 762, 48, 102, 233, 1019, 527, 472, 527, 589, 648, 699, 754, 756, 754, 1620, 1957, 185, 215, 308, 344, 112, 43, 85, 425, 568, 629, 232, 155, 174, 188, 222, 295, 396, 410, 419, 425, 107, 209, 38],
        [2, 2, 2, 1787, 818, 1285, 1454, 588, 282, 716, 811, 903, 1008, 759, 437, 316, 374, 434, 492, 543, 595, 606, 597, 1443, 1814, 187, 197, 312, 345, 91, 16, 46, 371, 526, 596, 253, 132, 180, 195, 218, 298, 388, 405, 415, 421, 108, 208, 33],
        [3, 1, 1, 2406, 1570, 2026, 2120, 713, 341, 714, 14, 68, 150, 952, 494, 495, 549, 607, 662, 716, 767, 780, 771, 1251, 1643, 258, 179, 234, 258, 76, 42, 68, 229, 347, 418, 139, 124, 118, 131, 154, 215, 323, 334, 341, 347, 118, 159, 24],
        [3, 1, 2, 1222, 660, 1081, 1220, 746, 278, 672, 696, 788, 843, 697, 402, 329, 387, 442, 496, 551, 598, 620, 605, 1091, 1517, 264, 173, 260, 283, 61, 18, 33, 189, 319, 399, 160, 92, 133, 152, 167, 236, 334, 348, 357, 362, 116, 157, 23],
        [3, 1, 3, 434, 368, 710, 840, 715, 275, 605, 181, 235, 289, 613, 349, 217, 271, 325, 380, 436, 484, 498, 489, 820, 1211, 253, 192, 275, 291, 19, 15, 31, 156, 301, 371, 150, 137, 127, 141, 175, 212, 321, 334, 343, 349, 123, 168, 25],
        [3, 2, 1, 3393, 1626, 2048, 2169, 699, 324, 686, 16, 70, 199, 963, 543, 470, 524, 585, 643, 693, 748, 751, 748, 1372, 1662, 229, 244, 326, 357, 156, 44, 85, 576, 717, 765, 295, 162, 180, 193, 223, 293, 392, 406, 414, 420, 130, 231, 29],
        [3, 2, 2, 2304, 723, 1112, 1276, 732, 261, 648, 669, 761, 864, 714, 452, 314, 372, 432, 488, 538, 589, 600, 591, 1211, 1533, 234, 254, 368, 397, 165, 19, 50, 499, 651, 709, 309, 131, 199, 218, 241, 320, 409, 425, 435, 440, 133, 234, 27],
        [3, 2, 3, 1475, 435, 738, 894, 703, 264, 588, 174, 228, 329, 633, 404, 211, 265, 323, 380, 432, 484, 487, 484, 938, 1229, 225, 246, 358, 380, 95, 16, 47, 477, 644, 692, 299, 176, 185, 198, 239, 286, 386, 402, 411, 417, 141, 246, 29],
        [3, 3, 1, 4475, 1735, 2183, 2301, 531, 458, 814, 45, 111, 217, 981, 581, 557, 612, 669, 728, 784, 842, 843, 841, 1621, 1971, 186, 309, 383, 415, 291, 43, 67, 759, 942, 976, 504, 185, 202, 215, 239, 309, 407, 422, 430, 436, 239, 284, 55],
        [3, 3, 2, 3266, 789, 1204, 1365, 563, 392, 767, 733, 837, 917, 716, 485, 387, 445, 501, 558, 613, 668, 678, 670, 1442, 1826, 190, 323, 429, 459, 311, 19, 32, 666, 860, 903, 516, 154, 222, 242, 258, 337, 425, 442, 452, 457, 245, 291, 54],
        [3, 3, 3, 2464, 476, 801, 953, 550, 381, 688, 213, 279, 358, 624, 415, 272, 326, 380, 438, 496, 552, 554, 551, 1118, 1469, 183, 309, 413, 436, 228, 16, 29, 649, 858, 892, 506, 199, 206, 219, 253, 301, 400, 417, 426, 432, 254, 303, 55],
        [4, 1, 1, 2340, 1507, 1888, 1980, 712, 387, 740, 36, 100, 185, 1056, 468, 502, 558, 615, 670, 724, 775, 788, 779, 1256, 1676, 271, 167, 226, 256, 76, 42, 69, 212, 342, 424, 107, 122, 104, 119, 140, 202, 310, 322, 329, 335, 118, 159, 30],
        [4, 1, 2, 1218, 620, 966, 1102, 745, 322, 700, 793, 894, 953, 781, 377, 334, 394, 449, 503, 557, 604, 626, 611, 1095, 1550, 278, 157, 249, 278, 62, 18, 34, 174, 315, 408, 129, 90, 118, 139, 152, 222, 320, 335, 344, 349, 116, 157, 29],
        [4, 1, 3, 445, 341, 622, 749, 714, 314, 629, 226, 289, 346, 682, 332, 221, 277, 331, 385, 441, 490, 504, 494, 823, 1242, 266, 193, 292, 316, 30, 17, 36, 137, 294, 376, 117, 128, 122, 142, 177, 217, 326, 340, 349, 355, 122, 169, 32],
        [4, 1, 4, 59, 246, 533, 626, 707, 257, 548, 260, 405, 476, 478, 315, 178, 234, 288, 340, 394, 450, 459, 450, 661, 1069, 274, 170, 204, 258, 21, 15, 39, 154, 316, 401, 70, 86, 112, 125, 139, 203, 304, 318, 327, 332, 113, 143, 23],
        [4, 2, 1, 3418, 1563, 1906, 2023, 697, 365, 708, 36, 101, 234, 1065, 518, 477, 533, 594, 651, 701, 756, 758, 755, 1377, 1692, 242, 227, 315, 351, 156, 43, 87, 549, 703, 763, 242, 160, 160, 176, 204, 275, 375, 389, 397, 403, 130, 231, 36],
        [4, 2, 2, 2261, 684, 992, 1153, 730, 302, 672, 762, 865, 971, 795, 428, 319, 379, 438, 495, 544, 595, 607, 598, 1215, 1564, 247, 233, 352, 387, 165, 19, 51, 474, 639, 709, 258, 128, 178, 200, 221, 300, 389, 406, 416, 422, 133, 234, 34],
        [4, 2, 3, 1439, 409, 647, 799, 701, 298, 608, 216, 280, 385, 700, 387, 214, 271, 328, 385, 437, 489, 492, 489, 941, 1257, 237, 248, 377, 408, 115, 18, 53, 443, 625, 685, 243, 165, 177, 198, 240, 289, 391, 407, 417, 423, 139, 247, 38],
        [4, 2, 4, 1064, 314, 556, 674, 695, 247, 534, 246, 394, 513, 499, 372, 176, 232, 290, 344, 394, 454, 452, 449, 778, 1084, 247, 222, 285, 344, 82, 16, 56, 418, 604, 667, 169, 126, 161, 175, 195, 269, 361, 378, 387, 393, 127, 218, 28],
        [4, 3, 1, 4872, 1609, 1949, 2061, 553, 466, 770, 58, 134, 244, 1014, 552, 516, 573, 630, 686, 741, 798, 799, 797, 1515, 1862, 202, 292, 371, 408, 292, 43, 69, 727, 924, 969, 444, 183, 181, 197, 218, 290, 389, 404, 412, 418, 238, 284, 63],
        [4, 3, 2, 3512, 708, 1013, 1169, 585, 400, 730, 792, 906, 990, 742, 458, 355, 415, 471, 526, 580, 634, 644, 635, 1342, 1724, 207, 301, 412, 448, 312, 18, 33, 638, 844, 900, 458, 151, 199, 222, 236, 316, 404, 422, 432, 438, 245, 291, 61],
        [4, 3, 3, 2671, 421, 656, 803, 569, 388, 656, 240, 316, 398, 646, 395, 247, 304, 358, 413, 469, 525, 527, 524, 1037, 1384, 198, 311, 432, 463, 252, 18, 35, 610, 834, 880, 442, 189, 198, 219, 254, 304, 404, 422, 431, 437, 252, 304, 64],
        [4, 3, 4, 2094, 325, 563, 676, 563, 327, 572, 272, 430, 527, 443, 374, 207, 263, 317, 370, 425, 488, 485, 482, 858, 1196, 209, 285, 339, 399, 208, 16, 38, 565, 794, 842, 359, 149, 181, 194, 208, 282, 373, 391, 400, 406, 237, 273, 55],
        [4, 4, 1, 5234, 1639, 1991, 2096, 502, 412, 811, 42, 154, 265, 1164, 568, 554, 608, 666, 729, 780, 843, 842, 840, 1427, 1796, 184, 242, 280, 309, 233, 43, 67, 589, 906, 919, 403, 192, 150, 166, 187, 256, 355, 371, 379, 385, 264, 300, 68],
        [4, 4, 2, 3990, 729, 1046, 1195, 534, 346, 766, 860, 1010, 1095, 862, 475, 390, 448, 504, 565, 616, 676, 684, 675, 1260, 1663, 187, 240, 310, 338, 251, 18, 32, 515, 841, 865, 420, 160, 166, 188, 202, 280, 368, 387, 397, 402, 268, 304, 66],
        [4, 4, 3, 3216, 437, 684, 824, 522, 331, 685, 251, 363, 445, 743, 420, 280, 335, 390, 451, 504, 565, 565, 563, 970, 1338, 181, 265, 344, 367, 193, 18, 34, 485, 830, 843, 405, 198, 167, 188, 223, 270, 370, 389, 399, 405, 275, 317, 69],
        [4, 4, 4, 2621, 340, 591, 697, 517, 268, 597, 293, 488, 585, 525, 400, 239, 293, 348, 407, 459, 527, 522, 520, 798, 1156, 194, 240, 254, 305, 152, 16, 36, 459, 808, 825, 337, 157, 153, 167, 180, 252, 343, 362, 371, 377, 262, 288, 60],
    ];

    // Extra worth, for the player, of two kinds of item being on the table together, in the order above (the
    // player's nine, then the dealer's nine): row 0 is the first item with each later one, and so on.
    private static readonly int[][] Together =
    [
        [-18, 8, 94, 76, -28, 100, 50, 0, -56, -39, -4, 25, -52, 2, 5, 0, 1],
        [-23, 13, -27, -28, -17, 15, -8, -31, -12, -8, -133, -133, -30, 0, -35, -3],
        [24, -23, 0, 8, 1, -55, 12, 0, 0, -20, -35, 7, -13, 3, 4],
        [16, 10, 29, 27, 8, 5, -2, 1, -1, 4, -6, 1, -8, 0],
        [-9, 48, -82, -10, 5, 0, 0, 18, -16, -28, -1, -24, -1],
        [-14, -34, 3, -8, 0, 0, -34, -67, -46, 0, 0, -5],
        [57, -3, 9, -1, 0, -3, -1, -11, -34, 4, -9],
        [-33, 28, 2, 0, 20, 11, 5, 56, -47, -2],
        [7, 0, 0, -19, 4, -6, 21, -6, -1],
        [1, 2, -18, 6, 51, 0, 0, 8],
        [0, 2, 0, 1, 3, 1, -1],
        [0, 0, 0, 0, -1, -1],
        [4, -3, -10, 32, 0],
        [-1, 0, 41, -5],
        [13, 7, 1],
        [7, 1],
        [1],
    ];

    // Extra worth, for the player, of 0, 1, ... 8 items on a tray: the player's, then the dealer's.
    private static readonly int[] TraySize = [0, 88, 204, 318, 360, 318, 276, 233, 198, 0, -32, -73, -77, -76, -75, -73, -72, -71];

    // The same numbers laid out for lookup: [cell] and [cell * Row + side * 81 + item * 9 + count].
    private static readonly double[] Base = new double[3 * 4 * 4];
    private static readonly double[] Worth = new double[3 * 4 * 4 * Row];
    // The pairs added up for a whole tray, a tray being one bit for each kind on it: pairs on the player's tray,
    // pairs on the dealer's, and one item of the player's [item * Trays + tray] with everything on the dealer's.
    private const int Trays = 1 << Kinds;
    private static readonly double[] YourPairs = new double[Trays], HisPairs = new double[Trays], AcrossPairs = new double[Kinds * Trays];

    // The network: rows for the counts 0..8 of nine items for two sides, then one for each cell.
    private const int HealthRows = Row, Rows = HealthRows + 3 * 4 * 4;
    // Hidden units, a multiple of sixteen.
    private const int Units = 48;
    // The hidden units' rows, what each row adds straight to the log-odds, and the units' own weights.
    private static readonly float[] Hidden = new float[Rows * Units], Direct = new float[Rows], Out = new float[Units];

    static ReloadDon()
    {
        var packed = MemoryMarshal.Cast<byte, short>(Convert.FromBase64String(PackedWeights));
        for (int i = 0; i < Hidden.Length; i++) Hidden[i] = packed[i] / WeightScale;
        for (int i = 0; i < Rows; i++) Direct[i] = packed[Hidden.Length + i] / WeightScale;
        for (int i = 0; i < Units; i++) Out[i] = packed[Hidden.Length + Rows + i] / WeightScale;

        foreach (var line in Learned)
        {
            int cell = Cell(line[0], line[1], line[2]), next = 4;
            Base[cell] = line[3] / 1000.0;
            for (int item = 0; item < 2 * Kinds; item++)
            for (int count = 1; count < Counts; count++)
            {
                // Counts past the game's limit are worth what the limit is.
                int at = cell * Row + item * Counts + count;
                Worth[at] = count <= GameState.DoubleOrNothingLimits[item % Kinds] ? line[next++] / 1000.0 : Worth[at - 1];
            }
        }
        for (int a = 0; a < 2 * Kinds; a++)
        for (int b = a + 1; b < 2 * Kinds; b++)
        for (int tray = 0; tray < Trays; tray++)
        {
            double worth = Together[a][b - a - 1] / 1000.0;
            bool Has(int item) => (tray >> item % Kinds & 1) != 0;
            if (a >= Kinds) { if (Has(a) && Has(b)) HisPairs[tray] += worth; }
            else if (b < Kinds) { if (Has(a) && Has(b)) YourPairs[tray] += worth; }
            else if (Has(b)) AcrossPairs[a * Trays + tray] += worth;
        }
    }

    private static int Cell(int maxHp, int playerHp, int dealerHp) => (maxHp - 2) * 16 + (playerHp - 1) * 4 + dealerHp - 1;

    /// <summary>The next box: 2 to 5 items, all as likely (the game's RoundManager.GenerateRandomBatches).</summary>
    private const int SmallestBox = 2, LargestBox = 5;
    /// <summary>The last load the game lays out, from 0. A round that outlasts it repeats it, box included.</summary>
    private const int LastLoad = 4;

    /// <summary>
    /// How many items of the next box won't fit on the player's tray as it is now, on average. The size of the box
    /// depends on nothing the player sees, so every size counts the same, until the last load: from there on the
    /// next box is as large as this one.
    /// </summary>
    public static double ItemsInTheWay(GameState s)
    {
        int over = s.PlayerItems.Sum() - GameState.Slots;
        if (s.LoadIndex >= LastLoad && s.ItemsPerBox > 0) return Math.Max(0, over + s.ItemsPerBox);
        int lost = 0;
        for (int box = SmallestBox; box <= LargestBox; box++) lost += Math.Max(0, over + box);
        return (double)lost / (LargestBox - SmallestBox + 1);
    }

    /// <summary>
    /// What an item that doesn't fit costs, in log-odds. The score below never counts one item more as a loss, so it
    /// leaves this out. Learned from trays searched in the next load, each with the same tray an item short.
    /// </summary>
    private const double LostItem = 0.35;

    /// <summary>The chance <paramref name="score"/> at the end of a load, without the items the next box can't give.</summary>
    public static double WithoutLostItems(GameState s, double score)
    {
        double lost = ItemsInTheWay(s);
        return lost == 0 ? score : score / (score + (1 - score) * Math.Exp(LostItem * lost));
    }

    /// <summary>Chance the player wins the round.</summary>
    public static double Evaluate(GameState s)
    {
        if (s.PlayerHp <= 0) return 0;
        if (s.DealerHp <= 0) return 1;
        return Evaluate(s, s.MaxHp, s.PlayerHp, s.DealerHp);
    }

    // The same with the items of s and these healths.
    private static double Evaluate(GameState s, int maxHp, int playerHp, int dealerHp)
    {
        // Double or nothing rounds start on 2 to 4 health. More (a hand-written state file) is scaled down to 4.
        int max = Math.Clamp(maxHp, 2, 4);
        int Fit(int hp) => maxHp > 4 ? Math.Min((hp * 4 + maxHp - 1) / maxHp, 4) : Math.Min(hp, max);
        int cell = Cell(max, Fit(playerHp), Fit(dealerHp));
        double odds = Base[cell];
        int yours = cell * Row, his = yours + Kinds * Counts;
        int yourTray = 0, hisTray = 0, yourCount = 0, hisCount = 0;
        for (int i = 0; i < Kinds; i++, yours += Counts, his += Counts)
        {
            int you = s.PlayerItems[i], he = s.DealerItems[i];
            if (you > 0) { odds += Worth[yours + Math.Min(you, Counts - 1)]; yourTray |= 1 << i; yourCount += you; }
            if (he > 0) { odds -= Worth[his + Math.Min(he, Counts - 1)]; hisTray |= 1 << i; hisCount += he; }
        }
        odds += YourPairs[yourTray] + HisPairs[hisTray];
        odds += (TraySize[Math.Min(yourCount, 8)] + TraySize[Counts + Math.Min(hisCount, 8)]) / 1000.0;
        for (int left = yourTray; left != 0; left &= left - 1)
            odds += AcrossPairs[BitOperations.TrailingZeroCount(left) * Trays + hisTray];
        return 1 / (1 + Math.Exp(-(SumWeight * odds + Network(s, cell))));
    }

    // Log-odds the network adds, with the items of s and the healths of this cell.
    private static double Network(GameState s, int cell)
    {
        // The rows this position uses. An item nobody holds has a row of zeros, which the next one overwrites.
        Span<int> rows = stackalloc int[2 + 2 * Kinds];
        int health = HealthRows + cell, used = 1;
        rows[0] = health * Units;
        float odds = Direct[health];
        int[] yours = s.PlayerItems, his = s.DealerItems;
        for (int i = 0; i < Kinds; i++)
        {
            int you = i * Counts + Math.Min(yours[i], Counts - 1), he = (Kinds + i) * Counts + Math.Min(his[i], Counts - 1);
            rows[used] = you * Units;
            used += yours[i] > 0 ? 1 : 0;
            rows[used] = he * Units;
            used += his[i] > 0 ? 1 : 0;
            odds += Direct[you] + Direct[he];
        }

        ref float hidden = ref MemoryMarshal.GetArrayDataReference(Hidden), weight = ref MemoryMarshal.GetArrayDataReference(Out);
        var total = Vector256<float>.Zero;
        for (int unit = 0; unit < Units; unit += 16)
        {
            Vector256<float> a = Vector256<float>.Zero, b = a;
            foreach (int row in rows[..used])
            {
                a += Vector256.LoadUnsafe(ref hidden, (nuint)(row + unit));
                b += Vector256.LoadUnsafe(ref hidden, (nuint)(row + unit + 8));
            }
            total += Vector256.Max(a, Vector256<float>.Zero) * Vector256.LoadUnsafe(ref weight, (nuint)unit)
                     + Vector256.Max(b, Vector256<float>.Zero) * Vector256.LoadUnsafe(ref weight, (nuint)unit + 8);
        }
        return odds + Vector256.Sum(total);
    }
}
