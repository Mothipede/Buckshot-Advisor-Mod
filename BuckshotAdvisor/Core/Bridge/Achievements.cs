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
    public const string Cash70K = "ach1";         // EndingManager.BeginEnding: cashed out, at the end of any run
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
        [Cash70K] = "70K",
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
    /// (70K always, Nope! before doubling, 140K after, 1000K over 1,000,000), in one line.
    /// </summary>
    public static string? Note(PhaseMessage phase) => phase.Phase switch
    {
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
        null => One(has, $"Lose a round for {Names(KnowWhenToQuit)}"),
        >= 1 and <= 2 => One(has, $"Lose round {roundWon + 1} for {Names(KnowWhenToQuit)}"),
        _ => null,
    };

    /// <summary>"Nope!"; "140K" and "1000K"; "70K", "140K" and "1000K".</summary>
    private static string Names(params IEnumerable<string> ids)
    {
        var names = ids.Select(id => $"\"{SteamNames[id]}\"").ToList();
        return names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];
    }

    /// <summary>One sentence of a note, for <paramref name="Count"/> achievements.</summary>
    /// <param name="Unknown">Steam didn't answer: ", if you don't have it" (or "them") is added.</param>
    public sealed record Hint(string Text, bool Unknown, int Count = 1)
    {
        public override string ToString() => Text + (Unknown ? $", if you don't have {(Count == 1 ? "it" : "them")}" : "") + ".";
    }

    /// <summary>A hint for one achievement, by what Steam says: none when the player has it.</summary>
    public static Hint? HintFor(bool? has, string text) => has == true ? null : new Hint(text, Unknown: has == null);

    /// <summary>
    /// The hints, one sentence a line, and under them once what kind of achievements they are
    /// (<see cref="AdviceText.SteamTag"/>, or <see cref="AdviceText.SteamTags"/> for more than one,
    /// drawn after an arrow). Null when there is none.
    /// </summary>
    public static string? Compose(params IEnumerable<Hint?> hints)
    {
        var all = hints.OfType<Hint>().ToList();
        if (all.Count == 0) return null;
        return string.Join("\n", all) + "\n" + (all.Sum(h => h.Count) == 1 ? AdviceText.SteamTag : AdviceText.SteamTags);
    }

    /// <summary>A note for one achievement: none when the player has it.</summary>
    private static string? One(bool? has, string text) => Compose(HintFor(has, text));

    private static string? CashOutNote(PhaseMessage phase)
    {
        var earns = new List<string> { Cash70K };
        if (phase.Doubled == false) earns.Add(Nope);
        if (phase.Doubled == true) earns.Add(Doubled140K);
        if (phase.Cash > MillionCash) earns.Add(Million1000K);
        // Each on its own: the ones Steam says they lack, and the ones it didn't answer for.
        var missing = earns.Where(id => phase.Has(id) == false).ToList();
        var unknown = earns.Where(id => phase.Has(id) == null).ToList();
        return Compose(
            missing.Count > 0 ? new Hint($"Cash out now for {Names(missing)}", Unknown: false, missing.Count) : null,
            unknown.Count > 0 ? new Hint($"Cash out now for {Names(unknown)}", Unknown: true, unknown.Count) : null);
    }
}
