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
    public const string BronzeGates = "ach2";     // Heaven._ready: died for good (the last round of a normal match)
    // Achievement ids as the game names them, with where the game unlocks each.
    public const string ChasingLosses = "ach3";   // IntroManager.SelectedPill: the pills taken
    public const string Nope = "ach5";            // EndingManager.BeginEnding: cashed out of double or nothing, never doubled
    public const string Doubled140K = "ach6";     // the same, after doubling at least once
    public const string Million1000K = "ach7";    // the same, over 1,000,000
    public const string CoinFlip = "ach8";        // ShotgunShooting: a blank at yourself with as many live as blank, no magnifying glass or burner phone this turn
    public const string KnowWhenToQuit = "ach10"; // DeathManager.MainDeathRoutine: died in double or nothing over 1,000,000
    public const string NameTaken = "ach11";      // SignatureManager.Input_Enter: GOD entered on the waiver
    public const string FullHouse = "ach12";      // all 9 kinds of item used in one turn (stolen ones count)
    public const string Why = "ach13";            // ShotgunShooting: a live at yourself, the magnifying glass used this turn
    public const string SoakItIn = "ach14";       // IntroManager.CountTimer: over 60 s between the two doors
    public const string GoingOutWithStyle = "ach15"; // ShotgunShooting: a live at yourself, the handsaw used this turn
    public const string HighRollers = "ach16";    // the leaderboard showing at least one score

    /// <summary>The names Steam shows, exactly.</summary>
    public static readonly IReadOnlyDictionary<string, string> SteamNames = new Dictionary<string, string>
    {
        [Cash70K] = "70K",
        [BronzeGates] = "Bronze Gates",
        [ChasingLosses] = "Chasing Losses",
        [Nope] = "Nope!",
        [Doubled140K] = "140K",
        [Million1000K] = "1000K",
        [CoinFlip] = "Coin Flip",
        [KnowWhenToQuit] = "Know When To Quit",
        [NameTaken] = "Name Taken",
        [FullHouse] = "Full House",
        [Why] = "Why?",
        [SoakItIn] = "Soak It In",
        [GoingOutWithStyle] = "Going Out With Style!",
        [HighRollers] = "High Rollers",
    };

    /// <summary>The cash over which cashing out unlocks 1000K, and dying unlocks Know When To Quit.</summary>
    public const long MillionCash = 1_000_000;

    /// <summary>
    /// The note for the phase, or null. "Door" and "Pills": the leaderboard (High Rollers). "Pills":
    /// take them (Chasing Losses). "Hallway": stay a minute
    /// (Soak It In). "Waiver": enter GOD (Name Taken). "DoubleOrNothing": what cashing out now unlocks
    /// (70K always, Nope! before doubling, 140K after, 1000K over 1,000,000), in one line.
    /// </summary>
    public static string? Note(PhaseMessage phase) => phase.Phase switch
    {
        // Each phase gets its note, unless the player already has the achievement.
        "Door" => Compose(Leaderboard(phase)),
        "Pills" => Compose(HintFor(phase.Has(ChasingLosses), $"Take the pills for {Names(ChasingLosses)}"), Leaderboard(phase)),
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

    private static Hint? Leaderboard(PhaseMessage phase) =>
        HintFor(phase.Has(HighRollers), $"Look at the leaderboard for {Names(HighRollers)}");

    /// <summary>The cheapest way to find what Steam says about an achievement: true, false or null (no answer).</summary>
    public delegate bool? Answers(string id);

    /// <summary>
    /// The note for the player's turn, or null: what they could do now for the achievements earned
    /// with the shotgun, each while Steam doesn't say they have it. <paramref name="used"/> is what
    /// the game counts as used this turn (RoundManager.playerCurrentTurnItemArray, stolen items too).
    /// Bronze Gates: the last round of a normal match. Coin Flip: as many live as blank (as the
    /// shells really are, after an inverter too), the magnifying glass and burner phone unused. Why? and Going Out With Style!: holding the
    /// magnifying glass or the handsaw, or having used it. Full House: 2 or fewer kinds of item
    /// short of all 9.
    /// </summary>
    public static string? TurnNote(GameState state, IReadOnlySet<Item> used, Answers has)
    {
        // What the player knows about the chambered shell.
        double live = state.Remaining == 0 ? 0 : state.ChanceCurrentLive();
        bool knownLive = live >= 1, knownBlank = live <= 0;
        bool Holds(Item item) => state.PlayerItems[(int)item] > 0;

        // Bronze Gates: dying in the last round of a normal match (no heaven in double or nothing).
        Hint? bronze = state.SuddenDeath && !state.DoubleOrNothing
            ? HintFor(has(BronzeGates), $"Die this round for {Names(BronzeGates)}") : null;

        // Coin Flip: a blank at yourself at even odds, without having peeked this turn. The game counts
        // the shells as they really are. After an inverter on an unknown shell, Live and Blank still
        // count it as it was: the real counts are even only if it was live (now blank), one more live
        // than blank here, and then the blank is in the chamber.
        bool invertedUnknown = state.CurrentInverted && state.Remaining > 0 && state.Known[0] == ShellKnowledge.Unknown;
        bool even = invertedUnknown ? state.Live == state.Blank + 2 : state.Live == state.Blank && state.Live > 0;
        Hint? coin = even && !knownLive
                && !used.Contains(Item.MagnifyingGlass) && !used.Contains(Item.BurnerPhone)
            ? HintFor(has(CoinFlip), knownBlank ? $"Shoot yourself now for {Names(CoinFlip)}" : $"Shoot yourself and get a blank for {Names(CoinFlip)}")
            : null;

        // Why? and Going Out With Style!: a live at yourself after using the item this turn. Used:
        // shoot yourself (unless it's known blank). Held: use it first, then shoot yourself.
        Hint? ShootLive(Item item, string id, string first) =>
            used.Contains(item)
                ? knownBlank ? null
                : HintFor(has(id), knownLive ? $"Shoot yourself now for {Names(id)}" : $"Shoot yourself with a live round for {Names(id)}")
            : Holds(item) && !knownBlank ? HintFor(has(id), $"{first}, then shoot yourself with a live round for {Names(id)}")
            : null;
        Hint? why = ShootLive(Item.MagnifyingGlass, Why, "Use the magnifying glass");
        Hint? style = ShootLive(Item.Handsaw, GoingOutWithStyle, "Saw off the barrel");

        // Full House: how many of the 9 kinds the player has used this turn or still holds.
        var kinds = Enum.GetValues<Item>().Count(k => used.Contains(k) || Holds(k));
        int short_ = GameState.ItemKinds - kinds;
        Hint? full = short_ switch
        {
            0 => HintFor(has(FullHouse), $"Use all 9 kinds of item this turn for {Names(FullHouse)}"),
            1 or 2 => HintFor(has(FullHouse), $"Get {short_} more kind{(short_ == 1 ? "" : "s")} of item, then use all 9 in one turn, for {Names(FullHouse)}"),
            _ => null,
        };
        // All in one note, in this order.
        return Compose(bronze, coin, why, style, full);
    }

    /// <summary>"Nope!"; "140K" and "1000K"; "70K", "140K" and "1000K".</summary>
    private static string Names(params IEnumerable<string> ids)
    {
        // Quoted, joined with commas and a final "and".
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
        // Drop the ones the player has; nothing left, no note.
        var all = hints.OfType<Hint>().ToList();
        if (all.Count == 0) return null;
        // One sentence a line, then the tag (plural when it covers more than one achievement).
        return string.Join("\n", all) + "\n" + (all.Sum(h => h.Count) == 1 ? AdviceText.SteamTag : AdviceText.SteamTags);
    }

    /// <summary>A note for one achievement: none when the player has it.</summary>
    private static string? One(bool? has, string text) => Compose(HintFor(has, text));

    private static string? CashOutNote(PhaseMessage phase)
    {
        // Which achievements cashing out now would unlock.
        var earns = new List<string> { Cash70K };
        if (phase.Doubled == false) earns.Add(Nope);
        if (phase.Doubled == true) earns.Add(Doubled140K);
        if (phase.Cash > MillionCash) earns.Add(Million1000K);
        // All in one sentence: the ones Steam says they lack and the ones it didn't answer for, with
        // ", if you don't have them" as soon as there is one it didn't answer for.
        var earn = earns.Where(id => phase.Has(id) != true).ToList();
        bool unknown = earn.Any(id => phase.Has(id) == null);
        return earn.Count == 0 ? null : Compose(new Hint($"Cash out now for {Names(earn)}", unknown, earn.Count));
    }
}

/// <summary>
/// What live mode keeps for the achievement notes as the game goes on: Steam's answers, whether
/// Know When To Quit is at stake in the run, and the items the player used this turn.
/// </summary>
public sealed class AchievementWatch
{
    private bool _quitAtStake;      // went again over 1,000,000: dying this run unlocks Know When To Quit
    private bool? _hasQuit;         // and whether Steam says they have it (null: it didn't answer)
    private readonly Dictionary<string, bool> _achieved = []; // every answer Steam gave, by id (see Remember)
    private readonly HashSet<Item> _usedThisTurn = []; // as the game counts them for its achievements
    private bool _turnHadUsedCount; // the player's last turn message carried that count (the game may lack it)

    /// <summary>
    /// The achievement note for this step (see <see cref="Achievements"/>). After going again from
    /// double or nothing over 1,000,000: Know When To Quit at the run's first step and after each
    /// round won but the last, until the run is over.
    /// </summary>
    public string? PhaseNote(PhaseMessage phase, string? before)
    {
        // On the double or nothing screen: note whether Know When To Quit is at stake.
        if (phase.Phase == "DoubleOrNothing")
        {
            _quitAtStake = Achievements.KnowWhenToQuitAtStake(phase);
            _hasQuit = phase.Has(Achievements.KnowWhenToQuit);
            return Achievements.Note(phase);
        }
        // Nothing at stake: just the phase's own note.
        if (!_quitAtStake) return Achievements.Note(phase);
        if (before == "DoubleOrNothing")
        {
            // Cashed out instead: nothing at stake.
            if (phase.Phase is "CashOut" or "Savor" or "Ending" or "Menu") { _quitAtStake = false; return null; }
            return Achievements.KnowWhenToQuitNote(_hasQuit);
        }
        // The run is over: nothing at stake any more.
        if (phase.Phase is "Won" or "Lost" or "Died" or "Ending" or "Menu") _quitAtStake = false;
        return phase.Phase == "RoundWon" ? Achievements.KnowWhenToQuitNote(_hasQuit, phase.Round) : null;
    }

    /// <summary>The note for the player's turn in <paramref name="state"/> (see <see cref="Achievements.TurnNote"/>).</summary>
    public string? TurnNote(GameState state) =>
        Achievements.TurnNote(state, _usedThisTurn, id => _achieved.TryGetValue(id, out bool has) ? has : null);

    /// <summary>
    /// Keeps Steam's answers. One the player has stays had: an answer from earlier (a turn replayed
    /// after a reconnect) can't take it back.
    /// </summary>
    public void Remember(IReadOnlyDictionary<string, bool>? answers)
    {
        foreach (var (id, has) in answers ?? new Dictionary<string, bool>())
            if (has || !_achieved.ContainsKey(id)) _achieved[id] = has;
    }

    /// <summary>
    /// Keeps the kinds of item the player used this turn, as the game counts them for its achievements
    /// (RoundManager.playerCurrentTurnItemArray: what adrenaline steals counts too). It starts over
    /// with each load. From a bridge that sends the game's own count (<paramref name="bridgeCounts"/>,
    /// protocol 11), it starts over when that count is back to 0, so a turn kept after shooting a
    /// cuffed dealer goes by what the game does. From an older bridge, or when the player's last turn
    /// came without the count (the game's field is missing): with each shot that ends the player's
    /// turn, as a guess; a blank at themselves keeps it. A turn also says what Steam knows now.
    /// </summary>
    public void Track(BridgeMessage message, bool bridgeCounts)
    {
        switch (message)
        {
            // A new load: always a fresh start.
            case LoadMessage:
                _usedThisTurn.Clear();
                break;
            // The item the player used, and the one adrenaline stole with it.
            case ItemMessage { By: Side.Player } item:
                _usedThisTurn.Add(item.Item);
                if (item.Stolen is { } stolen) _usedThisTurn.Add(stolen);
                break;
            // The player's turn, with the game's own count when the bridge sends it: 0 means the
            // game started a new turn, anything else that it carried on from the last one.
            case TurnMessage { Side: Side.Player } turn:
                _turnHadUsedCount = turn.UsedThisTurn != null;
                if (turn.UsedThisTurn == 0) _usedThisTurn.Clear();
                break;
            // No count to go by: guess from the shot.
            case ShotMessage shot when !(bridgeCounts && _turnHadUsedCount) && !(shot.Shooter == Side.Player && shot.Target == Side.Player && shot.Result == Shell.Blank):
                _usedThisTurn.Clear();
                break;
        }
        // The turn says what Steam knows now, before its advice is shown.
        if (message is TurnMessage answered) Remember(answered.Achieved);
    }
}
