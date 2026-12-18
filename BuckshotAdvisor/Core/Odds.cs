namespace BuckshotAdvisor.Core;

/// <summary>How chances are written for the player.</summary>
public static class Odds
{
    /// <summary>How close to 0 or 1 a chance must be to count as certain, and only then read 0% or 100%.</summary>
    public const double Sure = 1e-9;

    /// <summary>
    /// "74%". Only a certainty reads 100% or 0%: anything short of it stops at 99.9% / 0.1%, so a
    /// near-sure shot never looks like it can't miss.
    /// </summary>
    public static string Percent(double p, int decimals = 0)
    {
        // Only a real certainty reads 100% or 0%.
        if (p >= 1 - Sure) return "100%";
        if (p <= Sure) return "0%";
        // Round to the asked number of decimals.
        double shown = Math.Round(p * 100, decimals, MidpointRounding.AwayFromZero);
        // Rounding must never turn a near-certainty into 100% or 0%.
        if (shown >= 100) return "99.9%";
        if (shown <= 0) return "0.1%";
        // Format with the right number of decimals.
        return shown.ToString(decimals == 0 ? "0" : "0." + new string('0', decimals)) + "%";
    }
}