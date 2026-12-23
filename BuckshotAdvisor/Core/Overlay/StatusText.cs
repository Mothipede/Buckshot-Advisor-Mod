using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// The statuses live mode puts on the panel between the advice: the intro, the match's steps, its
/// end, and the luck flashes. Kept here, beside <see cref="AdviceText"/>, so the overlay can tell
/// them apart without reaching into live mode.
/// </summary>
public static class StatusText
{
    public const string WaitingForGame = "Waiting for the game to start...";

    /// <summary>The main menu's status.</summary>
    public const string MenuStatus = "Waiting for a singleplayer game...";

    /// <summary>The small line under the splash, thanking the player (see <see cref="SplashStatus"/>).</summary>
    public const string ThanksLine = "Thanks for using Buckshot Advisor.";

    /// <summary>
    /// The splash: the maker's name on its own prompt line, "Loading..." on the next, and
    /// <see cref="ThanksLine"/> marked to go small and pulsing under them.
    /// </summary>
    public const string SplashStatus = "Buckshot Advisor by Møth.\nLoading...\n" + AdviceText.ThanksMark + ThanksLine;

    /// <summary>
    /// Whether <paramref name="status"/> means no match is on: the main menu, or no game at the
    /// table (left mid-match, or the game is gone). An achievement note may follow on its own lines.
    /// </summary>
    public static bool IsOutOfMatch(string status) =>
        status.StartsWith(MenuStatus, StringComparison.Ordinal) || status.StartsWith(WaitingForGame, StringComparison.Ordinal);

    /// <summary>
    /// The start of any death's status, for the few seconds until the next scene; the start of the status
    /// at the gates and in the restroom after a lost run, by who ended it (see <see cref="AfterLoss"/>); and the dealer beaten.
    /// </summary>
    public const string DiedStatus = "You died", LostStatus = "The dealer got you this time.",
        SelfLostStatus = "You killed yourself.", WonStatus = "You beat the dealer. Nice.";

    /// <summary>
    /// Whether <paramref name="status"/> ends the play at the table: the player dead, back in the
    /// restroom after a lost run, or the dealer beaten. The next advice starts it again.
    /// </summary>
    public static bool EndsPlay(string status) =>
        status.StartsWith(DiedStatus, StringComparison.Ordinal) || status.StartsWith(LostStatus, StringComparison.Ordinal)
        || status.StartsWith(SelfLostStatus, StringComparison.Ordinal)
        || status.StartsWith(WonStatus, StringComparison.Ordinal);

    /// <summary>In the restroom before a match, without and with double or nothing's pills on offer.</summary>
    public const string DoorStatus = "Get yourself ready, then go through the door.",
        PillsStatus = "Take the pills (or not), get yourself ready, then go through the door.";

    /// <summary>From the yes to double or nothing's pills until the screen is back; then <see cref="DoorStatus"/>.</summary>
    public const string PillsTakenStatus = "LET IT RIDE!!!";

    /// <summary>As the player shoots themselves against the advice with a shell that would kill them (see LiveMode.OnAim).</summary>
    public const string WhyStatus = "Why?";

    /// <summary>A death by the shot that got <see cref="WhyStatus"/>: the player did it on purpose.</summary>
    public const string SuicideStatus = DiedStatus + " (suicide).";

    /// <summary>The start of the restroom's status after the defibrillator brought the player back.</summary>
    public const string RevivedStatus = "The defibrillator brought you back.";

    /// <summary>
    /// Whether <paramref name="status"/> is a revival: the match goes on. The stats on offer are those of the match so far.
    /// </summary>
    public static bool MatchGoesOn(string status) =>
        status.StartsWith(RevivedStatus, StringComparison.Ordinal);

    /// <summary>
    /// Whether the detailed stats stay on offer when <paramref name="status"/> follows <paramref name="previous"/>:
    /// back in the restroom after any death (a lost double or nothing run restarts there within seconds)
    /// or outside a match. Any other status drops them, so they are gone once the player leaves the
    /// restroom. So does the restroom reached from the menu: that is a new game, with nothing played yet.
    /// </summary>
    public static bool KeepsStats(string status, string? previous) =>
        IsOutOfMatch(status) || (InRestroom(status) && previous?.StartsWith(MenuStatus, StringComparison.Ordinal) != true);

    /// <summary>
    /// The <paramref name="status"/> right after a lost run (the recap at the gates, or what to do in the
    /// restroom), with who ended it first.
    /// <paramref name="bySelf"/>: the player's own shot or medicine ended it.
    /// </summary>
    public static string AfterLoss(string status, bool bySelf = false) => $"{(bySelf ? SelfLostStatus : LostStatus)} {status}";

    private static bool InRestroom(string status) =>
        status.StartsWith(AfterLoss(DoorStatus), StringComparison.Ordinal) || status.StartsWith(AfterLoss(PillsStatus), StringComparison.Ordinal)
        || status.StartsWith(AfterLoss(DoorStatus, bySelf: true), StringComparison.Ordinal)
        || status.StartsWith(AfterLoss(PillsStatus, bySelf: true), StringComparison.Ordinal)
        || status.StartsWith(RevivedStatus, StringComparison.Ordinal)
        || status.StartsWith(PillsTakenStatus, StringComparison.Ordinal)
        || status.StartsWith(DoorStatus, StringComparison.Ordinal) || status.StartsWith(PillsStatus, StringComparison.Ordinal);

    /// <summary>Shown when cheat mode is on but the game still has a bridge from before it.</summary>
    public const string OldBridgeStatus = "Cheat mode needs the newer game bridge. Run the advisor's setup again, then restart the game.";

    /// <summary>
    /// On the way to the table: <see cref="SeatStatus"/> first, then after LiveMode.SeatWalkTime just
    /// <see cref="SeatSettledStatus"/> until the waiver is offered.
    /// </summary>
    public const string SeatStatus = "Steady your nerves.\nWalking to the table...";
    public const string SeatSettledStatus = "Steady your nerves.";

    /// <summary>What to say at the first item box of a new round.</summary>
    public const string FirstBoxStatus = "Take your items from the box.";

    /// <summary>
    /// What to show for each step of the intro and the match (see <see cref="PhaseMessage"/>), or
    /// null when there is nothing to say: at "Table" the advice takes over, and unknown names are
    /// skipped. <paramref name="round"/> is the round on the game's indicator, when the phase has one.
    /// </summary>
    public static string? PhaseStatus(string? phase, int? round = null) => phase switch
    {
        "Splash" => SplashStatus,
        "Menu" => MenuStatus,
        "Door" => DoorStatus,
        "Pills" => PillsStatus,
        "PillsTaken" => PillsTakenStatus,
        "Revived" => round is { } n
            ? $"{RevivedStatus} Move through the door for another go at round {n}."
            : $"{RevivedStatus} Go through the door.",
        "Hallway" => "Build up some courage, then go through the next door.",
        "Seat" => SeatStatus,
        "WaiverOffered" => "Pick up the waiver.",
        "Waiver" => "Sign the waiver.",
        "God" => "GOD", // GOD typed on the waiver, or the rare form pulled from the item box
        "Rounds" => "Looking at the rounds and health...", // the counter shows the round, then the charges
        "ClearingTable" => "Clearing the table...", // last round's items swept off before the new box
        "Charges" => "Checking the health...", // the camera on the counter: your look, like the opening one
        "Items" => "New items. Take your items from the box.",
        "ItemsFull" => "Out of space. The rest stays in the box.",
        "Loading" => "The dealer is loading the shotgun...",
        "Reload" => "Out of shells. A new load is coming...",
        "FinalRound" => "Final round. At 2 health or less the defibrillator is cut: no more healing.",
        "RoundWon" => round is { } n and >= 1 and <= 2
            ? $"Round {n} won. On to round {n + 1}."
            : "Round won. On to the next one.",
        "Died" or "Lost" => DiedStatus + ".",
        "Heaven" => LostStatus,
        "Won" => WonStatus,
        "DoubleOrNothing" => "Double or nothing? Your call.",
        "CashOut" => "Open the briefcase to take the cash.",
        "Savor" => "Savor it.",
        "Ending" => "You made it out with the cash. Well played.",
        _ => null,
    };

    /// <summary>"1 of 4 picked.", up to "4 of 4 picked.".</summary>
    public static string BoxProgress(string picked, string allowed) => $"{picked} of {allowed} picked.";

    /// <summary>Once the box is put away, until the game moves on.</summary>
    public const string HoldOnStatus = "Hold on...";

    /// <summary>How unlikely the result of a shot must have been to earn a flash (3 in 10 or less).</summary>
    public const double FlashAtMost = 0.3;

    /// <summary>
    /// "Lucky." / "Unlucky." (or "Dealer got ..." for his shots) for a shot whose result had at most
    /// <see cref="FlashAtMost"/> chance, from the public chance the chambered shell was live just
    /// before it. Good for the shooter: live at the other side, blank at themselves.
    /// </summary>
    public static string? LuckFor(ShotMessage shot, double chanceLive)
    {
        // Chance of what actually happened.
        bool live = shot.Result == Shell.Live;
        double chance = live ? chanceLive : 1 - chanceLive;
        if (chance <= 0 || chance > FlashAtMost) return null; // 0: the shells don't add up
        // Good for the shooter: live at the other side, or blank at themselves.
        bool good = live == (shot.Target != shot.Shooter);
        return shot.Shooter == Side.Player
            ? good ? AdviceText.LuckyFlash : AdviceText.UnluckyFlash
            : good ? AdviceText.DealerLuckyFlash : AdviceText.DealerUnluckyFlash;
    }
}
