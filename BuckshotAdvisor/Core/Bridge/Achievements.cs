namespace BuckshotAdvisor.Core.Bridge;

/// <summary>
/// The game's Steam achievements the advisor points out, by the id the game unlocks them with
/// (AchievementManager.UnlockAchievement) and the name Steam shows for them. The notes go under the
/// status of the phase where the achievement can be earned, only while Steam says the player
/// doesn't have it yet, or "if you don't have it yet" when Steam didn't answer.
/// </summary>
public static class Achievements
{
    public const string ChasingLosses = "ach3";   // IntroManager.SelectedPill: the pills taken
    public const string Overdose = "ach4";        // DonUnlockManager.IncrementAmount: the 10th time, over all runs
    public const string Nope = "ach5";            // EndingManager.BeginEnding: cashed out of double or nothing, never doubled
    public const string Doubled140K = "ach6";     // the same, after doubling at least once
    public const string Million1000K = "ach7";    // the same, over 1,000,000
    public const string KnowWhenToQuit = "ach10"; // DeathManager.MainDeathRoutine: died in double or nothing over 1,000,000
    public const string NameTaken = "ach11";      // SignatureManager.Input_Enter: GOD on the waiver
    public const string SoakItIn = "ach14";       // IntroManager.CountTimer: over 60 s between the two doors
    public const string HighRollers = "ach16";    // LeaderboardManager.UpdateDisplay: leaderboard rows on the restroom screen

    /// <summary>The names Steam shows, exactly.</summary>
    public static readonly IReadOnlyDictionary<string, string> SteamNames = new Dictionary<string, string>
    {
        [ChasingLosses] = "Chasing Losses",
        [Overdose] = "Overdose",
        [Nope] = "Nope!",
        [Doubled140K] = "140K",
        [Million1000K] = "1000K",
        [KnowWhenToQuit] = "Know When To Quit",
        [NameTaken] = "Name Taken",
        [SoakItIn] = "Soak It In",
        [HighRollers] = "High Rollers",
    };

    /// <summary>Times the pills must be taken, over all runs, for Overdose.</summary>
    public const int OverdosePills = 10;

    /// <summary>The cash over which cashing out unlocks 1000K, and losing unlocks Know When To Quit.</summary>
    public const long MillionCash = 1_000_000;

    private const string IfNotYet = ", if you don't have it yet";

    /// <summary>
    /// The note to show under the phase's status, or null. "Pills": take them (Chasing Losses,
    /// then Overdose with the count so far), check the leaderboard (High Rollers). "Hallway": stay a
    /// minute (Soak It In). "Waiver": sign as GOD (Name Taken). "DoubleOrNothing": what cashing out
    /// now unlocks (Nope!, 140K, 1000K), and over 1,000,000 with 1000K in hand, what losing unlocks
    /// (Know When To Quit).
    /// </summary>
    public static string? Note(PhaseMessage phase)
    {
        var lines = phase.Phase switch
        {
            "Pills" => PillsNotes(phase),
            "Hallway" => One(phase.Has(SoakItIn), $"stay here for a minute for the {Name(SoakItIn)} achievement"),
            "Waiver" => One(phase.Has(NameTaken), $"sign as GOD for the {Name(NameTaken)} achievement"),
            "DoubleOrNothing" => CashOutNotes(phase),
            _ => [],
        };
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private static string Name(string id) => $"\"{SteamNames[id]}\"";

    /// <summary>A note for one achievement: none when the player has it.</summary>
    private static List<string> One(bool? has, string text) => has switch
    {
        true => [],
        false => [$"Note: {text}."],
        null => [$"Note: {text}{IfNotYet}."],
    };

    private static List<string> PillsNotes(PhaseMessage phase)
    {
        // Taken before means Chasing Losses was unlocked then; ten times means Overdose too.
        bool? chasing = phase.Has(ChasingLosses) ?? (phase.Pills > 0 ? true : null);
        bool? overdose = phase.Has(Overdose) ?? (phase.Pills >= OverdosePills ? true : null);
        var notes = One(chasing, $"take the pills for the {Name(ChasingLosses)} achievement");
        if (notes.Count == 0)
        {
            string soFar = phase.Pills is { } n ? $" ({n} of {OverdosePills} so far)" : $" ({OverdosePills} times in all)";
            notes = One(overdose, $"take the pills for the {Name(Overdose)} achievement{soFar}");
        }
        // The restroom screen only works through Steam: no note when Steam didn't answer.
        if (phase.Has(HighRollers) == false)
            notes.Add($"Note: check the leaderboard on the screen for the {Name(HighRollers)} achievement.");
        return notes;
    }

    private static List<string> CashOutNotes(PhaseMessage phase)
    {
        var earns = new List<string>();
        if (phase.Doubled == false) earns.Add(Nope);
        if (phase.Doubled == true) earns.Add(Doubled140K);
        bool overMillion = phase.Cash > MillionCash;
        if (overMillion) earns.Add(Million1000K);
        // Steam answers for all of them or none.
        bool answered = earns.Any(id => phase.Has(id) != null);
        var missing = answered ? earns.Where(id => phase.Has(id) == false).ToList() : earns;
        var notes = new List<string>();
        if (missing.Count > 0)
        {
            string names = string.Join(" and ", missing.Select(Name));
            string what = missing.Count == 1 ? "achievement" : "achievements";
            string ifNot = answered ? "" : missing.Count == 1 ? IfNotYet : ", if you don't have them yet";
            notes.Add($"Note: cash out now for the {names} {what}{ifNot}.");
        }
        // Dying in double or nothing over 1,000,000 unlocks it: only pointed out once cashing out
        // there is no longer worth an achievement.
        if (overMillion && phase.Has(Million1000K) == true && phase.Has(KnowWhenToQuit) == false)
            notes.Add($"Note: going again and losing unlocks the {Name(KnowWhenToQuit)} achievement.");
        return notes;
    }
}
