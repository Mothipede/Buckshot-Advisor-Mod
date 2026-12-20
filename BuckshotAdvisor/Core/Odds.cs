namespace BuckshotAdvisor.Core;

/// <summary>How chances are written for the player.</summary>
public static class Odds
{
    /// <summary>How close to 0 or 1 a chance must be to count as certain, and only then read 0% or 100%.</summary>
    public const double Sure = 1e-9;

    /// <summary>A chance close enough to 1 to count as a certain win (see <see cref="Sure"/>).</summary>
    public static bool IsSureWin(double p) => p >= 1 - Sure;
    /// <summary>A chance close enough to 0 to count as a certain loss.</summary>
    public static bool IsSureLoss(double p) => p <= Sure;

    /// <summary>
    /// "74%". Only a certainty reads 100% or 0%: anything short of it stops at 99.9% / 0.1% (with
    /// more decimals, 99.999% / 0.001%), so a near-sure shot never looks like it can't miss.
    /// <paramref name="trim"/> drops trailing zeros: up to that many decimals, "50%" not "50.000%".
    /// </summary>
    public static string Percent(double p, int decimals = 0, bool trim = false)
    {
        // Only a real certainty reads 100% or 0%.
        if (IsSureWin(p)) return "100%";
        if (IsSureLoss(p)) return "0%";
        // Round to the asked number of decimals.
        double shown = Math.Round(p * 100, decimals, MidpointRounding.AwayFromZero);
        // Rounding must never turn a near-certainty into 100% or 0%: it stops one last decimal short.
        int places = Math.Max(1, decimals);
        double step = Math.Pow(10, -places);
        if (shown >= 100) return (100 - step).ToString("0." + new string('0', places)) + "%";
        if (shown <= 0) return step.ToString("0." + new string('0', places)) + "%";
        // Format with the right number of decimals.
        return shown.ToString(decimals == 0 ? "0" : "0." + new string(trim ? '#' : '0', decimals)) + "%";
    }

    /// <summary>As exact as the panel's info view shows it: up to 3 decimals, "33.333%", "50%".</summary>
    public static string Exact(double p) => Percent(p, 3, trim: true);
}
