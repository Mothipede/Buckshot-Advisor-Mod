using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Core.Bridge;

/// <summary>
/// The game's Steam achievements the advisor points out, by the id the game unlocks them with
/// (AchievementManager.UnlockAchievement) and the name Steam shows for them. A note goes under the
/// status where the achievement can be earned while Steam says the player doesn't have it, with
/// "if you don't have it" when Steam didn't answer, and none when Steam says they have it.
/// </summary>
public static class Achievements
{
    // Achievement ids as the game names them, with where the game unlocks each.
    public const string ChasingLosses = "ach3";   // IntroManager.SelectedPill: the pills taken
    public const string Nope = "ach5";            // EndingManager.BeginEnding: cashed out of double or nothing, never doubled
    public const string Doubled140K = "ach6";     // the same, after doubling at least once
    public const string Million1000K = "ach7";    // the same, over 1,000,000
    public const string KnowWhenToQuit = "ach10"; // DeathManager.MainDeathRoutine: died in double or nothing over 1,000,000
    public const string NameTaken = "ach11";      // SignatureManager.Input_Enter: GOD entered on the waiver
    public const string SoakItIn = "ach14";       // IntroManager.CountTimer: over 60 s between the two doors

    /// <summary>The names Steam shows, exactly.</summary>
    public static readonly IReadOnlyDictionary<string, string> SteamNames = new Dictionary<string, string>
    {
        [ChasingLosses] = "Chasing Losses",
        [Nope] = "Nope!",
        [Doubled140K] = "140K",
        [Million1000K] = "1000K",
        [KnowWhenToQuit] = "Know When To Quit",
        [NameTaken] = "Name Taken",
        [SoakItIn] = "Soak It In",
    };

    /// <summary>The cash over which cashing out unlocks 1000K, and dying unlocks Know When To Quit.</summary>
    public const long MillionCash = 1_000_000;

    /// <summary>
    /// The note for the phase, or null. "Pills": take them (Chasing Losses). "Hallway": stay a minute
    /// (Soak It In). "Waiver": enter GOD (Name Taken). "DoubleOrNothing": what cashing out now unlocks
    /// (Nope! before doubling, 140K after, 1000K over 1,000,000), in one line.
    /// </summary>
    public static string? Note(PhaseMessage phase) => phase.Phase switch
    {
        // Each phase gets its note, unless the player already has the achievement.
        "Pills" => One(phase.Has(ChasingLosses), $"Take the pills for {Names(ChasingLosses)}"),
        "Hallway" => One(phase.Has(SoakItIn), $"Stay a minute for {Names(SoakItIn)}"),
        "Waiver" => One(phase.Has(NameTaken), $"Enter GOD for {Names(NameTaken)}"),
        "DoubleOrNothing" => CashOutNote(phase),
        _ => null,
    };

    /// <summary>
    /// Whether going again from this double or nothing screen puts Know When To Quit on the line
    /// (dying in a run started over 1,000,000 unlocks it) and Steam doesn't say they have it.
    /// </summary>
    public static bool KnowWhenToQuitAtStake(PhaseMessage phase) =>
        phase.Phase == "DoubleOrNothing" && phase.Cash > MillionCash && phase.Has(KnowWhenToQuit) != true;

    /// <summary>
    /// While a run started over 1,000,000 is on: at its start, "Lose a round for ..."; after round
    /// <paramref name="roundWon"/> is won, "Lose round n+1 for ...". None after the last round.
    /// </summary>
    public static string? KnowWhenToQuitNote(bool? has, int? roundWon = null) => roundWon switch
    {
        // At the start of the run.
        null => One(has, $"Lose a round for {Names(KnowWhenToQuit)}"),
        // After round 1 or 2 is won.
        >= 1 and <= 2 => One(has, $"Lose round {roundWon + 1} for {Names(KnowWhenToQuit)}"),
        _ => null,
    };

    /// <summary>"Nope!", or "140K" and "1000K".</summary>
    private static string Names(params IEnumerable<string> ids) =>
        string.Join(" and ", ids.Select(id => $"\"{SteamNames[id]}\""));

    /// <summary>
    /// The sentence, with ", if you don't have it" when Steam didn't answer, and under it what kind
    /// of achievement it is (<see cref="AdviceText.SteamTag"/>, drawn after an arrow).
    /// </summary>
    private static string Sentence(string text, bool unknown, int count = 1) =>
        text + (unknown ? $", if you don't have {(count == 1 ? "it" : "them")}" : "") + ".\n"
        + (count == 1 ? AdviceText.SteamTag : AdviceText.SteamTags);

    /// <summary>A note for one achievement: none when the player has it.</summary>
    private static string? One(bool? has, string text) => has switch
    {
        true => null,
        false => Sentence(text, unknown: false),
        null => Sentence(text, unknown: true),
    };

    private static string? CashOutNote(PhaseMessage phase)
    {
        // Which achievements cashing out now would unlock.
        var earns = new List<string>();
        if (phase.Doubled == false) earns.Add(Nope);
        if (phase.Doubled == true) earns.Add(Doubled140K);
        if (phase.Cash > MillionCash) earns.Add(Million1000K);
        // Each on its own: the ones Steam says they lack, and the ones it didn't answer for.
        var missing = earns.Where(id => phase.Has(id) == false).ToList();
        var unknown = earns.Where(id => phase.Has(id) == null).ToList();
        var parts = new List<string>();
        if (missing.Count > 0) parts.Add(Sentence($"Cash out now for {Names(missing)}", unknown: false, missing.Count));
        if (unknown.Count > 0) parts.Add(Sentence($"Cash out now for {Names(unknown)}", unknown: true, unknown.Count));
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }
}
