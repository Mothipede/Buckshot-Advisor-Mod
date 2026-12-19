using System.Net.Sockets;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// `BuckshotAdvisor live`: waits for the game, tracks what the player can see, and shows the best
/// moves (in the console and the overlay) every time it is the player's turn to act.
///
/// Cheat mode (<see cref="SetCheat"/>, switched from the overlay): two trackers see every message, a
/// fair one and a cheat one that also uses the real shell order (see <see cref="KnowledgeTracker"/>).
/// The advice comes from the cheat one while cheat mode is on, so switching it off goes straight back
/// to exactly the fair advice. The luck flashes always use the fair odds: what the shot looked like.
/// </summary>
public sealed class LiveMode(IAdviceSink sink)
{
    /// <summary>
    /// The search for the player's move. It starts as soon as the position is known (see
    /// <see cref="StartEarlySolve"/>), while the game is still putting the gun down, racking or
    /// finishing an item, so by the time the player can act it is usually done already.
    /// </summary>
    public const int SolveBudgetMs = 1500;
    private const int DealerTurnBudgetMs = 300; // the dealer's turn card: he acts again within a second or two

    /// <summary>
    /// Runs the "why" for each advice off the listener's thread, so the next game message isn't
    /// held up. Tests swap in a synchronous runner.
    /// </summary>
    public Action<Action> RunInBackground { get; init; } = work => Task.Run(work);

    // Every message and switch is handled under this lock, one at a time.
    private readonly object _gate = new();
    private KnowledgeTracker _tracker = new();                  // what the player can see
    private KnowledgeTracker _cheatTracker = new(cheat: true);  // the same, plus the real shell order
    private bool _cheat;            // cheat mode is on: advise from _cheatTracker
    private bool _oldBridge;        // the game's bridge is older than cheat mode (protocol < 4)
    private bool _sendsAchievements; // the game's bridge says which achievements the player has (protocol 9)
    private bool _quitAtStake;      // went again over 1,000,000: dying this run unlocks Know When To Quit
    private bool? _hasQuit;         // and whether Steam says they have it (null: it didn't answer)
    private bool _sendsTurnAchievements; // the bridge also says which of the shotgun's achievements the player has (protocol 10)
    private readonly Dictionary<string, bool> _achieved = []; // every answer Steam gave, by id (see RememberAchieved)
    private readonly HashSet<Item> _usedThisTurn = []; // as the game counts them for its achievements
    private bool _sendsUsedCount;   // the bridge says when the game starts the player's count over (protocol 11)
    private bool _turnHadUsedCount; // the player's last turn message carried that count (the game may lack it)
    // The last "shells don't add up" reason shown, so it's shown once.
    private string? _lastProblem;
    // Key of the position whose advice is on screen (null when a status is up).
    private UInt128? _lastAdvised;
    private EarlySolve? _early;     // the player's next position, searched ahead of their turn
    private bool _atTable = true; // until the bridge says otherwise
    private bool _waitForLoad;     // a phase is on screen: whatever advice was current is stale
    private bool _matchEnded;      // its status stays up while the game changes scenes
    private bool _afterRoundWon;   // the next item box is the first of a new round
    private int _flash;            // the flash on screen (0: none); a later one cancels its end
    // Counts flashes, so each one can tell whether a later one replaced it.
    private int _flashCount;
    private readonly List<Action> _held = []; // what comes during a flash, shown once it ends
    // Counts followed moves and luck over the match, for the recap.
    private readonly MatchRecap _recap = new();
    private string? _waiverStatus;   // "Sign the waiver." while it is on screen: the name slots go under it
    private string _waiverName = ""; // the name typed on the waiver so far
    private string? _boxStatus;      // the item box's line while it is on screen: the picks go under it
    private string _picks = "";      // items taken from the box so far, "1/4"
    private string? _lastPhase;      // the last phase: a GOD right after the box is the form pulled from it (GodHumWanted)
    private bool _warnedGameUpdated; // the game-updated pop-up has been put up this session (see CompatMessage)
    private int _replayLeft;         // messages still to come of the bridge's replay (see ReplayMessage)
    private string? _endStatus;      // the "Lost"/"Ending" status with its recap, shown again if a reconnect re-sends the phase
    private MatchStats? _endStats;   // and its detailed stats, if any
    private bool _replaySeenBefore;  // that replay is of a load this session already counted in the recap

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

    /// <summary>The start of the statuses for the player shot down, the match lost and the dealer beaten.</summary>
    public const string DiedStatus = "Shot down", LostStatus = "The dealer got you this time.", WonStatus = "You beat the dealer. Nice.";

    /// <summary>
    /// Whether <paramref name="status"/> ends the play at the table: the player shot down (before the
    /// defibrillator), the match lost, or the dealer beaten. The next advice starts it again.
    /// </summary>
    public static bool EndsPlay(string status) =>
        status.StartsWith(DiedStatus, StringComparison.Ordinal) || status.StartsWith(LostStatus, StringComparison.Ordinal)
        || status.StartsWith(WonStatus, StringComparison.Ordinal);

    /// <summary>The first bridge protocol that can send the real shell order (see <see cref="ShellsMessage"/>).</summary>
    public const int CheatBridgeVersion = 4;

    /// <summary>
    /// The first bridge protocol that sends the achievements a phase can earn. An older bridge
    /// sends nothing about them, which isn't the same as Steam not answering: no notes then.
    /// </summary>
    public const int AchievementBridgeVersion = 9;
    /// <summary>The bridge also says which of the shotgun's achievements the player has, at the table (protocol 10).</summary>
    public const int TurnAchievementBridgeVersion = 10;
    /// <summary>The bridge's turn message also says how many items the game counts as used this turn (protocol 11).</summary>
    public const int UsedCountBridgeVersion = 11;

    /// <summary>Shown when cheat mode is on but the game still has a bridge from before it.</summary>
    public const string OldBridgeStatus = "Cheat mode needs the newer game bridge. Run the advisor's setup again, then restart the game.";

    /// <summary>
    /// Sends a message to the game's bridge (the cheat switch); false when no game is connected.
    /// <see cref="RunAsync"/> points it at the listener; tests watch it.
    /// </summary>
    public Func<BridgeMessage, bool> SendToGame { get; init; } = _ => false;

    /// <summary>The tracker the advice comes from: the cheat one while cheat mode is on.</summary>
    private KnowledgeTracker Active => _cheat ? _cheatTracker : _tracker;

    /// <summary>True while cheat mode is on.</summary>
    public bool Cheat { get { lock (_gate) return _cheat; } }

    /// <summary>
    /// Blind mode (the overlay's eye) went on or off: the recap notes it on each move after. Safe from any thread.
    /// </summary>
    public void SetBlind(bool on)
    {
        lock (_gate)
        {
            _recap.OnBlind(on);
        }
    }

    /// <summary>"New load" with its shell counts, which the game shows too, so blind mode keeps them.</summary>
    private void ShowLoad(LoadMessage load) => ShowStatus($"New load: {load.Live} live, {load.Blank} blank.");

    /// <summary>
    /// Switches cheat mode on or off: tells the game's bridge (which only sends the real shell order
    /// while it is on), the sinks, and the recap. If the panel shows a position (the player's advice
    /// or the dealer's turn card), it is worked out again from the other tracker: at once when
    /// switching off, or once the real shell order is in when switching on (see
    /// <see cref="_redoOnOrder"/>). Safe from any thread.
    /// </summary>
    public void SetCheat(bool on)
    {
        lock (_gate)
        {
            // Already in that mode: nothing to do.
            if (_cheat == on) return;
            _cheat = on;
            // Tell the game's bridge first.
            bool told = SendToGame(new CheatMessage(on));
            sink.ShowCheat(on);
            _recap.OnCheat(on);
            _lastProblem = Active.OutOfSyncReason;
            _redoOnOrder = false;
            if (on && _oldBridge) { ShowStatus(OldBridgeStatus); return; }
            // A status is up (between loads, a phase, a flash's end): the next turn brings the advice.
            if (_lastAdvised == null) return;
            // The bridge answers at once with the real shells: redo it then, not now and again then.
            if (on && told) { _redoOnOrder = true; return; }
            RedoPosition();
        }
    }

    /// <summary>
    /// Cheat mode was switched on while the panel showed a position: the shell order the bridge sends
    /// in answer redoes it (once), so the switch changes the numbers on screen without waiting for the
    /// player's or the dealer's next move.
    /// </summary>
    private bool _redoOnOrder;

    /// <summary>The position on the panel, worked out again: the dealer's turn card or the player's advice.</summary>
    private void RedoPosition()
    {
        _lastAdvised = null;
        CancelWhy();
        if (DealersTurnInPlay()) ShowDealerTurn();
        else ShowAdvice();
    }

    private bool _typedGodHummed; // GOD typed on the waiver already hummed once this session

    /// <summary>
    /// The GOD hum: always for the rare form pulled from the item box, but for GOD typed on the
    /// waiver only the first time this session, so retyping it can't spam it.
    /// </summary>
    private bool GodHumWanted(bool fromBox)
    {
        // From the item box: always hum.
        if (fromBox) return true;
        // Typed on the waiver: only the first time.
        if (_typedGodHummed) return false;
        _typedGodHummed = true;
        return true;
    }

    /// <summary>
    /// On the way to the table: <see cref="SeatStatus"/> first, then after <see cref="SeatWalkTime"/>
    /// just <see cref="SeatSettledStatus"/> until the waiver is offered.
    /// </summary>
    public const string SeatStatus = "Steady your nerves.\nWalking to the table...";
    public const string SeatSettledStatus = "Steady your nerves.";
    public static readonly TimeSpan SeatWalkTime = TimeSpan.FromSeconds(5.5);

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
        "Door" => "Get yourself ready, then go through the door.",
        "Pills" => "Take the pills or not, get yourself ready, then go through the door.",
        "Revived" => round is { } n
            ? $"The defibrillator brought you back. Move through the door for another go at round {n}."
            : "The defibrillator brought you back. Go through the door.",
        "Hallway" => "Build up some courage, then go through the next door.",
        "Seat" => SeatStatus,
        "WaiverOffered" => "Pick up the waiver.",
        "Waiver" => "Sign the waiver.",
        "God" => "GOD", // GOD typed on the waiver, or the rare form pulled from the item box
        "Rounds" => "Looking at the rounds and health...", // the counter shows the round, then the charges
        "Charges" => "Checking the health...", // the camera on the counter: your look, like the opening one
        "Items" => "New items. Take your items from the box.",
        "ItemsFull" => "Out of space. The rest stays in the box.",
        "Loading" => "The dealer is loading the shotgun...",
        "Reload" => "Out of shells. A new load is coming...",
        "FinalRound" => "Final round. At 2 health or less the defibrillator is cut: no more healing.",
        "RoundWon" => round is { } n and >= 1 and <= 2
            ? $"Round {n} won. On to round {n + 1}."
            : "Round won. On to the next one.",
        "Died" => round is { } n
            ? $"{DiedStatus} in round {n}. The defibrillator will bring you back."
            : $"{DiedStatus}. The defibrillator will bring you back.",
        "Lost" => LostStatus,
        "Won" => WonStatus,
        "DoubleOrNothing" => "Double or nothing? Your call.",
        "CashOut" => "Open the briefcase to take the cash.",
        "Savor" => "Savor it.",
        "Ending" => "You made it out with the cash. Well played.",
        _ => null,
    };

    /// <summary>
    /// The achievement note for this step (see <see cref="Achievements"/>). After going again from
    /// double or nothing over 1,000,000: Know When To Quit at the run's first step and after each
    /// round won but the last, until the run is over.
    /// </summary>
    private string? AchievementNote(PhaseMessage phase, string? before)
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

    /// <summary>Phases after which the game changes scene: their status stays up meanwhile.</summary>
    private static bool EndsTheMatch(string phase) => phase is "Died" or "Lost" or "Ending";

    /// <summary>Phases that come after the load they belong to, so its advice is still to come.</summary>
    private static bool KeepsTheLoad(string phase) => phase is "Loading" or "Table";

    /// <summary>Flashed for <see cref="FlashTime"/> after a shot went the unlikely way.</summary>
    public const string LuckyStatus = AdviceText.LuckyFlash;
    public const string UnluckyStatus = AdviceText.UnluckyFlash;
    public const string DealerLuckyStatus = AdviceText.DealerLuckyFlash;
    public const string DealerUnluckyStatus = AdviceText.DealerUnluckyFlash;

    /// <summary>How unlikely the result of a shot must have been to earn a flash (3 in 10 or less).</summary>
    public const double FlashAtMost = 0.3;

    public static readonly TimeSpan FlashTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Runs <c>work</c> after a delay, off the listener's thread (the end of a flash). Tests swap
    /// in one they trigger themselves.
    /// </summary>
    public Action<TimeSpan, Action> Schedule { get; init; } =
        (delay, work) => Task.Delay(delay).ContinueWith(_ => work(), TaskScheduler.Default);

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
            ? good ? LuckyStatus : UnluckyStatus
            : good ? DealerLuckyStatus : DealerUnluckyStatus;
    }

    // What the dealer did this load that could tell him the chambered shell (see DealerMayKnowShell).
    // Public moves only: the player sees him use these items too. Neither touches the advice, which
    // models the dealer's knowledge itself (Rules, DealerPolicy).
    private bool _dealerSawShell; // he used a magnifier or an inverter on the shell now chambered
    private bool _dealerPhoned;   // he used a burner phone at some point this load

    /// <summary>
    /// True when the dealer may have known the chambered shell, so his shot was no gamble and gets
    /// no "Dealer got lucky." / "Dealer got unlucky.":
    /// - he looked at it with a magnifier, or inverted it (the game's dealer only inverts a blank he
    ///   knows; DealerIntelligence.DealerChoice), until it leaves the gun;
    /// - in double or nothing, he used a burner phone this load: that dealer remembers the shell the
    ///   phone told him and shoots by it when it comes up (DealerIntelligence.FigureOutShell). Which
    ///   shell it was is his secret, so any of his later shots this load may be informed. In a normal
    ///   match the game's dealer never uses what his phone told him, so it doesn't count there.
    /// A dealer that knew from the counts alone (all live, all blank, the last shell) shot at 0% or
    /// 100%, which <see cref="LuckFor"/> never flashes anyway.
    /// </summary>
    private bool DealerMayKnowShell(bool doubleOrNothing) => _dealerSawShell || (doubleOrNothing && _dealerPhoned);

    /// <summary>
    /// Keeps <see cref="_dealerSawShell"/> and <see cref="_dealerPhoned"/> up to date: a load forgets
    /// both, a shell leaving the gun (shot or racked) forgets what he saw of it.
    /// </summary>
    private void WatchDealerKnowledge(BridgeMessage message)
    {
        switch (message)
        {
            case LoadMessage:
                _dealerSawShell = _dealerPhoned = false;
                break;
            case ShotMessage or EjectMessage:
                _dealerSawShell = false;
                break;
            case ItemMessage { By: Side.Dealer } item:
                // With adrenaline, what he took from the player is what he used.
                Item used = item.Item == Item.Adrenaline && item.Stolen is { } stolen ? stolen : item.Item;
                if (used is Item.MagnifyingGlass or Item.Inverter) _dealerSawShell = true;
                if (used == Item.BurnerPhone) _dealerPhoned = true;
                break;
        }
    }

    /// <summary>
    /// Listens for the game's bridge on 127.0.0.1:<paramref name="port"/> (newline-delimited JSON, see
    /// <see cref="Core.Bridge.BridgeListener"/>) and plays each match along: statuses between turns, advice
    /// on the player's turn. Returns the process exit code.
    /// </summary>
    /// <param name="port">The TCP port the bridge connects to.</param>
    /// <param name="overlay">Show advice in the separate overlay window.</param>
    public static async Task<int> RunAsync(int port, bool overlay)
    {
        // Status lines always go to the console; the overlay too unless --no-overlay.
        var console = new ConsoleAdviceSink();
        using var window = overlay ? OverlayProcessSink.Start() : null;
        if (window?.Problem is { } problem)
            console.ShowStatus($"No overlay window ({problem}).");
        await using var listener = new BridgeListener(port);

        // Send everything to both when there's an overlay.
        IAdviceSink sink = window != null ? new MultiAdviceSink(console, window) : console;

        Connect(sink, listener, console, window);

        // Start listening; a busy port means another advisor is already running.
        try { listener.Start(); }
        catch (SocketException e)
        {
            Console.Error.WriteLine($"Port {port} is busy ({e.Message}). Is Buckshot Advisor already open?");
            return 1;
        }

        console.ShowStatus(window is { Problem: null }
            ? "Buckshot Advisor is running. Ctrl+Alt+Q (or Ctrl+C here) to quit."
            : "Buckshot Advisor is running. Ctrl+C to quit.");
        sink.ShowStatus(WaitingForGame);
        BrainWarmUp.Start(); // the panel is up; the brain gets ready while the game starts

        // Wait until Ctrl+C or Ctrl+Alt+Q.
        var quit = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult(); };
        // Ctrl+Alt+Q on the overlay quits everything, not just the window.
        if (window != null)
        {
            window.QuitByUser += () => quit.TrySetResult();
            if (window.WasQuitByUser) quit.TrySetResult();
        }
        await quit.Task;
        Console.WriteLine("Buckshot Advisor closed.");
        return 0;
    }

    /// <summary>
    /// A live mode plugged into everything it works with: the game's messages from
    /// <paramref name="listener"/>, the cheat switch sent back to the game through it, and the switch
    /// behind the overlay's screws (<paramref name="cheatSwitch"/>, none without an overlay). Both
    /// `live` and the session the game starts (<see cref="GameSession"/>) are set up through here,
    /// so neither can miss a part.
    /// </summary>
    public static LiveMode Connect(IAdviceSink sink, BridgeListener listener, IAdviceSink console, ICheatSwitch? cheatSwitch)
    {
        // Live mode that sends the cheat switch to the game through the listener.
        var live = new LiveMode(sink) { SendToGame = listener.Send };
        live.Attach(listener, console);
        // The overlay's switches drive cheat mode and blind mode.
        if (cheatSwitch != null)
        {
            cheatSwitch.CheatSwitched += live.SetCheat;
            cheatSwitch.BlindSwitched += live.SetBlind;
        }
        return live;
    }

    /// <summary>
    /// Takes the game's messages from <paramref name="listener"/>. Unreadable lines are only
    /// mentioned on <paramref name="console"/>; a lost game shows "waiting" everywhere.
    /// </summary>
    public void Attach(BridgeListener listener, IAdviceSink console)
    {
        // A lost game: mute and show "waiting".
        listener.Disconnected += () => { lock (_gate) { sink.SetVolume(0); ShowStatus(WaitingForGame); } };
        // An unreadable line is only mentioned on the console.
        listener.BadLine += (_, error) => console.ShowStatus($"Skipped an unreadable game message ({error}).");
        // Every message goes to OnMessage.
        listener.MessageReceived += OnMessage;
    }

    /// <summary>Called on the listener's thread, one message at a time.</summary>
    public void OnMessage(BridgeMessage message)
    {
        lock (_gate)
        {
            try
            {
                Handle(message);
            }
            catch (Exception e)
            {
                // A bug in here must not take the listener down with it.
                ShowStatus($"Error reading the game ({message.GetType().Name}: {e.Message}).");
            }
        }
    }

    private void Handle(BridgeMessage message)
    {
        if (message is ReplayMessage replay)
        {
            // A new connection re-sends the load so far. Played before (the connection dropped and
            // came back), it is already in the recap; either way its shots are old news.
            _replayLeft = Math.Max(0, replay.Count);
            _replaySeenBefore = _tracker.HasLoad;
            return;
        }
        // Count down the replayed messages.
        bool replayed = _replayLeft > 0;
        if (replayed) _replayLeft--;
        // The game's volume: pass it to the overlay's sounds.
        if (message is VolumeMessage volume)
        {
            sink.SetVolume(volume.Level);
            return;
        }
        if (message is CompatMessage compat)
        {
            // Before the table gate: the bridge checks the game's scripts at the main menu. The
            // pop-up comes once per session, however often the bridge (re)connects and says it.
            if (compat.Missing.Count > 0 && !_warnedGameUpdated)
            {
                _warnedGameUpdated = true;
                sink.ShowGameUpdated(compat.Missing);
            }
            return;
        }
        if (message is HelloMessage hello)
        {
            // "unsupported" means no singleplayer table: the main menu, or multiplayer. Forget the
            // last match and ignore what follows (the bridge replays that old match after it) until
            // a singleplayer table appears.
            bool atTable = hello.Mode == "singleplayer";
            // A new connection starts fair: tell this bridge again that cheat mode is on.
            _oldBridge = hello.Version < CheatBridgeVersion;
            _sendsAchievements = hello.Version >= AchievementBridgeVersion;
            _sendsTurnAchievements = hello.Version >= TurnAchievementBridgeVersion;
            _sendsUsedCount = hello.Version >= UsedCountBridgeVersion;
            if (_cheat) SendToGame(new CheatMessage(true));
            if (!atTable && _atTable)
            {
                _tracker = new KnowledgeTracker();
                _cheatTracker = new KnowledgeTracker(cheat: true);
                _lastAdvised = null;
                CancelWhy();
                _lastProblem = null;
                // Left mid-match (quit to the menu): that match's recap is dropped, so it doesn't
                // add to the next one. After a death the match goes on after the revive: keep it.
                if (!_matchEnded) _recap.Take();
                // After a death or the ending the game passes through scenes with no table: keep
                // saying what happened rather than "waiting".
                if (!_matchEnded) ShowStatus(WaitingForGame);
            }
            _atTable = atTable;
            return;
        }
        // Where the player is in the intro or the match.
        if (message is PhaseMessage phase)
        {
            string? before = _lastPhase;
            _lastPhase = phase.Phase;
            RememberAchieved(phase.Achieved);
            // A reconnect re-sends the phase on screen. The recap was taken the first time, so taking
            // it again would come back empty: show the same status and stats again instead.
            if (_matchEnded && phase.Phase == before && phase.Phase is "Lost" or "Ending" && _endStatus is { } end)
            {
                ShowStatus(end);
                if (_endStats is { } again) Show(() => sink.ShowMatchStats(again), adds: true);
                return;
            }
            // The main menu always means the match is over: one left during the death scene (whose
            // "unsupported" hello keeps the recap for the revive) must not add to the next one.
            if (phase.Phase == "Menu") _recap.Take();
            // Checked before the "unsupported" gate: the first step happens on the main menu.
            // The first box of a new round gets its own words; later boxes are "new items". The
            // last round's warning and the health counter come between the win and its box.
            bool firstBox = _afterRoundWon && phase.Phase is "Items" or "ItemsFull" or "God";
            _afterRoundWon = phase.Phase == "RoundWon" || firstBox
                || (_afterRoundWon && phase.Phase is "FinalRound" or "Rounds");
            // Where the last move's win chance ended up, for the detailed stats.
            if (phase.Phase is "RoundWon" or "Won") _recap.OnRoundEnd(won: true);
            else if (phase.Phase is "Died" or "Lost") _recap.OnRoundEnd(won: false);
            // Show the phase's status (the first box of a round gets its own words).
            if ((firstBox && phase.Phase == "Items" ? FirstBoxStatus : PhaseStatus(phase.Phase, phase.Round)) is { } status)
            {
                // Add any achievement note under it.
                if (_sendsAchievements) status = AdviceText.WithNote(status, AchievementNote(phase, before));
                MatchStats? stats = null;
                // The match is over: add the recap.
                if (phase.Phase is "Lost" or "Ending")
                {
                    if (_recap.Take(out stats) is { } recap) status += " " + recap;
                    (_endStatus, _endStats) = (status, stats);
                }
                // The waiver and the box get extra lines under the status.
                if (phase.Phase == "Waiver") ShowWaiver(status);
                else if (phase.Phase == "Items") ShowBox(status);
                else ShowStatus(status);
                if (phase.Phase == "Seat") SettleSeat(status);
                // With the recap: the button for the detailed stats window. Gone with the next status.
                if (stats != null) Show(() => sink.ShowMatchStats(stats), adds: true);
                if (phase.Phase == "God" && GodHumWanted(fromBox: before is "Items" or "ItemsFull"))
                    sink.PlayCue(SoundCue.God);
                // The round, the match or the load is over: so is its advice. Not while the dealer
                // loads the shells just counted: their advice comes with the player's turn.
                if (!KeepsTheLoad(phase.Phase)) _waitForLoad = true;
                _matchEnded = EndsTheMatch(phase.Phase);
            }
            return;
        }
        if (message is NameMessage name)
        {
            // Each letter typed on the waiver fills the next slot under "Sign the waiver.".
            _waiverName = name.Name;
            if (_waiverStatus is { } waiver) ShowWaiver(waiver);
            return;
        }
        if (message is PicksMessage picks)
        {
            // Each item taken counts up under the box line. When the box goes away (no count any
            // more) the items are down: "Hold on..." until the game moves on.
            bool boxGone = picks.Picks == "" && _picks != "";
            _picks = picks.Picks ?? ""; // a malformed message may carry none
            if (boxGone && _boxStatus != null) ShowStatus(HoldOnStatus);
            else if (_boxStatus is { } box) ShowBox(box);
            return;
        }
        // Everything below is about the table: ignore it while not at one.
        if (!_atTable) return;

        // The odds the player shot at, before the shot is counted. Not InPlay(): the new health of
        // a killing shot comes before it.
        // A dealer that may have known the shell (see DealerMayKnowShell) didn't get lucky: he knew.
        // Nor does the player in cheat mode, who sees every shell. The dealer's luck still counts.
        string? luck = !replayed && message is ShotMessage shot && !_waitForLoad && _tracker.IsReady && _tracker.State.Remaining > 0
                && !(shot.Shooter == Side.Dealer && DealerMayKnowShell(_tracker.State.DoubleOrNothing))
                && !(shot.Shooter == Side.Player && _cheat)
            ? LuckFor(shot, _tracker.State.ChanceCurrentLive())
            : null;
        WatchDealerKnowledge(message);
        TrackItemsThisTurn(message);
        // The turn says what Steam knows now, before its advice is shown.
        if (message is TurnMessage turn) RememberAchieved(turn.Achieved);

        // A health drop in a state line is a shot about to be reported (its line follows), not news.
        bool hpDropped = message is StateMessage hp && (hp.PlayerHp < Active.State.PlayerHp || hp.DealerHp < Active.State.DealerHp);

        // Count the player's action for the recap, then update both trackers.
        if (!(replayed && _replaySeenBefore)) _recap.OnAction(message);
        _tracker.Apply(message);
        _cheatTracker.Apply(message);
        // A lucky or unlucky shot: count it and flash it.
        if (luck != null && _tracker.IsReady)
        {
            _recap.OnLuck(luck);
            Flash(luck);
        }

        // A replayed load puts nothing on the panel until it is all in: the bridge follows it with
        // the turn, if it is the player's; if it is the dealer's, his card says where things stand.
        bool show = !replayed;
        // Update the panel for what just happened.
        switch (message)
        {
            case LoadMessage load:
                _waitForLoad = false;
                _matchEnded = false;
                // The advice waits for the player's turn: the dealer loads these shells first.
                if (show) ShowLoad(load);
                break;
            // The player's turn: show the advice.
            case TurnMessage { Side: Side.Player } when show:
                ShowAdvice();
                break;
            // Something happened on the dealer's turn: update his card.
            case ShotMessage or ItemMessage or EjectMessage or InvertMessage when show && DealersTurnInPlay():
                ShowDealerTurn();
                break;
            // His tray and health after an item only come in the state line that follows the item's.
            case StateMessage when show && !hpDropped && DealersTurnInPlay():
                ShowDealerTurn();
                break;
            case ShellsMessage when _redoOnOrder && _cheat:
                _redoOnOrder = false;
                if (_lastAdvised != null) RedoPosition(); // unless a status took its place meanwhile
                break;
        }
        if (replayed && _replayLeft == 0 && DealersTurnInPlay()) ShowDealerTurn();

        // Tell the player once if the tracker lost count.
        if (Active.OutOfSyncReason != _lastProblem)
        {
            _lastProblem = Active.OutOfSyncReason;
            // Not between loads or after the match: a late event there must not replace the phase's
            // status (or the recap). The next load starts the count over anyway.
            if (_lastProblem != null && !_waitForLoad && !_matchEnded)
                ShowStatus($"Shells don't add up ({_lastProblem}). Advice is back at the next load.");
        }

        // Start searching the player's next position early.
        if (!replayed || _replayLeft == 0) StartEarlySolve();
    }

    /// <summary>
    /// Keeps Steam's answers. One the player has stays had: an answer from earlier (a turn replayed
    /// after a reconnect) can't take it back.
    /// </summary>
    private void RememberAchieved(IReadOnlyDictionary<string, bool>? answers)
    {
        foreach (var (id, has) in answers ?? new Dictionary<string, bool>())
            if (has || !_achieved.ContainsKey(id)) _achieved[id] = has;
    }

    /// <summary>
    /// The kinds of item the player used this turn, as the game counts them for its achievements
    /// (RoundManager.playerCurrentTurnItemArray: what adrenaline steals counts too). It starts over
    /// with each load. From a bridge that sends the game's own count (protocol 11), it starts over
    /// when that count is back to 0, so a turn kept after shooting a cuffed dealer goes by what the
    /// game does. From an older bridge, or when the player's last turn came without the count (the
    /// game's field is missing): with each shot that ends the player's turn, as a guess; a blank at
    /// themselves keeps it.
    /// </summary>
    private void TrackItemsThisTurn(BridgeMessage message)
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
            case ShotMessage shot when !(_sendsUsedCount && _turnHadUsedCount) && !(shot.Shooter == Side.Player && shot.Target == Side.Player && shot.Result == Shell.Blank):
                _usedThisTurn.Clear();
                break;
        }
    }

    /// <summary>A search started before the player's turn, for the position it was started on.</summary>
    private sealed record EarlySolve(UInt128 Key, Solver Solver, Task<List<MoveValue>> Moves);

    /// <summary>
    /// When the game has handed the turn to the player but isn't ready for them yet (the bridge's
    /// turn message comes once the shotgun can be picked up), starts their search in the background,
    /// so <see cref="ShowAdvice"/> only has to wait for what's left of it. A newer position stops
    /// the older search.
    /// </summary>
    private void StartEarlySolve()
    {
        // Only when it will be the player's turn with shells left.
        if (!InPlay() || Active.State.Remaining == 0 || Active.State.Turn != Side.Player) return;
        var state = Active.State.Clone();
        state.Normalize();
        var key = state.Key();
        // Already advised, or already being searched.
        if (key == _lastAdvised || _early?.Key == key) return;

        // Stop the older search, and the older position's reasons; this position replaces them.
        _early?.Solver.Stop();
        CancelWhy();
        // Not RunInBackground: the advice waits for this one, so it must always run. Its own thread,
        // not the thread pool, so it starts at once even while pool threads are busy or blocked.
        var solver = new Solver();
        _early = new EarlySolve(key, solver, Task.Factory.StartNew(() => solver.Analyze(state, SolveBudgetMs),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
    }

    /// <summary>The search for <paramref name="state"/>: the early one when it was for this position, else a new one.</summary>
    private (List<MoveValue> Moves, Solver Solver) SolvePlayerTurn(GameState state, UInt128 key)
    {
        var early = _early;
        _early = null;
        // The early search was for this position: wait for it to finish.
        if (early?.Key == key)
        {
            try { return (early.Moves.GetAwaiter().GetResult(), early.Solver); }
            catch (Exception) { /* solve it again below */ }
        }
        else early?.Solver.Stop();
        // Otherwise search now.
        var solver = new Solver();
        return (solver.Analyze(state, SolveBudgetMs), solver);
    }

    /// <summary>
    /// A load is being played and both are alive. The bridge sends the new health before the shot
    /// that changed it, so a killing shot never reads as the next turn.
    /// </summary>
    private bool InPlay() =>
        !_waitForLoad && Active.IsReady && Active.State.PlayerHp > 0 && Active.State.DealerHp > 0;

    /// <summary>The dealer is playing a load: his turn card is (or is about to be) on the panel.</summary>
    private bool DealersTurnInPlay() => InPlay() && Active.State.Turn == Side.Dealer && Active.State.Remaining > 0;

    /// <summary>A status replaces the advice on screen, and any reasons still on their way for it.</summary>
    private void ShowStatus(string status)
    {
        // A status replaces the advice, the waiver and the box.
        _statusCount++;
        _lastAdvised = null;
        CancelWhy();
        _waiverStatus = null;
        _boxStatus = null;
        Show(() => sink.ShowStatus(status));
    }

    private int _statusCount; // statuses shown so far, so a delayed change knows nothing came since

    /// <summary>
    /// <see cref="SeatWalkTime"/> after the walk to the table starts, drops its "Walking to the
    /// table..." line, leaving "Steady your nerves." (and any note under it). Only if nothing else
    /// has been put on the panel since.
    /// </summary>
    private void SettleSeat(string status)
    {
        int shown = _statusCount;
        Schedule(SeatWalkTime, () =>
        {
            lock (_gate)
            {
                if (_statusCount != shown || _lastPhase != "Seat") return;
                ShowStatus(status.Replace(SeatStatus, SeatSettledStatus));
            }
        });
    }

    /// <summary>
    /// The box's status with the items taken so far under it, "1 of 4 picked."; each pick updates it,
    /// up to "4 of 4 picked." while the last item is still in hand. Once the box is put away it is
    /// "Hold on..." (with the hopping dots) until the game moves on.
    /// </summary>
    private void ShowBox(string status)
    {
        // "Items ... 1 of 4 picked." when the picks are known.
        ShowStatus(_picks.Split('/') is [var picked, var allowed] ? $"{status}\n{BoxProgress(picked, allowed)}" : status);
        _boxStatus = status;
    }

    /// <summary>"1 of 4 picked.", up to "4 of 4 picked.".</summary>
    public static string BoxProgress(string picked, string allowed) => $"{picked} of {allowed} picked.";

    /// <summary>Once the box is put away, until the game moves on.</summary>
    public const string HoldOnStatus = "Hold on...";

    /// <summary>The waiver's status with the name typed so far in its slots; each letter updates it.</summary>
    private void ShowWaiver(string status)
    {
        _lastAdvised = null;
        CancelWhy();
        _waiverStatus = status;
        string name = _waiverName;
        Show(() => sink.ShowWaiver(status, name));
    }

    /// <summary>
    /// Puts something on the panel: in place of what is there, or added to it (the reasons for the
    /// advice). During a flash it waits for the flash to end.
    /// </summary>
    private void Show(Action show, bool adds = false)
    {
        // No flash on screen: show it straight away.
        if (_flash == 0)
        {
            show();
            return;
        }
        // During a flash: keep it for later (replacing what was held, unless it adds).
        if (!adds) _held.Clear();
        _held.Add(show);
    }

    /// <summary>
    /// Shows <paramref name="word"/> for <see cref="FlashTime"/> at least, then whatever came
    /// meanwhile. The advice before it was for the shell just fired: it doesn't come back.
    /// </summary>
    private void Flash(string word)
    {
        // Give this flash a number and clear what was waiting.
        int flash = ++_flashCount;
        _flash = flash;
        _held.Clear();
        _lastAdvised = null;
        CancelWhy();
        sink.ShowStatus(word);
        // The cue is for the player: the dealer's bad luck is good news, so it gets the lucky buzz.
        sink.PlayCue(word is LuckyStatus or DealerUnluckyStatus ? SoundCue.Lucky : SoundCue.Unlucky);
        // End the flash after FlashTime and show what came meanwhile.
        Schedule(FlashTime, () =>
        {
            lock (_gate)
            {
                if (_flash != flash) return; // a later flash ends itself
                _flash = 0;
                foreach (var show in _held) show();
                _held.Clear();
            }
        });
    }

    /// <summary>
    /// The dealer is playing: "Dealer's turn..." with your chance to win as things stand, the shells
    /// and the health, updated after each thing he does. A short search: he acts again soon.
    /// </summary>
    private void ShowDealerTurn()
    {
        // The dealer's position as the player sees it.
        var state = Active.State.Clone();
        state.Normalize();
        var key = state.Key();
        // Already shown for this position.
        if (key == _lastAdvised) return;

        // The player's reasons are stale now.
        CancelWhy();
        // Quick search, then show his card with the player's win chance.
        var solver = new Solver();
        solver.Analyze(state, DealerTurnBudgetMs);
        var advice = Advice.ForDealerTurn(state, solver.ValueOf(state), solver.DepthReached, solver.Exact);
        Show(() => sink.ShowAdvice(advice));
        _lastAdvised = key;
    }

    private void ShowAdvice()
    {
        // Before the first load (the game is starting, or it was already mid-load) there are no
        // shell counts to work from: keep waiting quietly for the next load. Nor once the round
        // is over.
        if (!InPlay() || Active.State.Remaining == 0 || Active.State.Turn != Side.Player) return;

        // The player's position, as the active tracker sees it.
        var state = Active.State.Clone();
        state.Normalize();
        var key = state.Key();
        if (key == _lastAdvised) return; // same position as the advice already on screen

        // Use the early search if it was for this position.
        var (moves, solver) = SolvePlayerTurn(state, key);
        var advice = Advice.From(state, moves, solver);
        if (_sendsTurnAchievements)
            advice = advice with { Note = Achievements.TurnNote(state, _usedThisTurn, id => _achieved.TryGetValue(id, out bool has) ? has : null) };
        Show(() => sink.ShowAdvice(advice));
        _lastAdvised = key; // only once it's really on screen, so a failure is retried
        // Note the advised move for the recap, then work out the reasons.
        var ranked = Recommender.Rank(state, moves);
        if (ranked.Count > 0 && advice.Best is { } best)
            _recap.OnAdvice(ranked[0].Move, eitherShot: best.Move == Advice.EitherShot, eitherEject: best.Move == Advice.EitherEject, label: best.Move, winChance: best.WinChance);
        ExplainLater(state, ranked.Take(Advice.MaxOptions).ToArray(), advice.Labels, key, solver.DepthReached);
    }

    /// <summary>Works out why each shown move scores what it does, and shows it if still current.</summary>
    private void ExplainLater(GameState state, IReadOnlyList<MoveValue> shown, IReadOnlyDictionary<Move, string> labels, UInt128 key, int depth)
    {
        // A newer position's reasons replace any still being worked out for an older one.
        CancelWhy();
        var cancel = new CancellationTokenSource();
        _whyCancel = cancel;
        RunInBackground(() => Explain(state, shown, labels, key, depth, cancel.Token));
    }

    /// <summary>Stops the reasons still being worked out: the position they were for is gone.</summary>
    private void CancelWhy()
    {
        _whyCancel?.Cancel();
        _whyCancel = null;
    }

    private CancellationTokenSource? _whyCancel; // the reasons being worked out now, if any

    private void Explain(GameState state, IReadOnlyList<MoveValue> shown, IReadOnlyDictionary<Move, string> labels, UInt128 key, int depth, CancellationToken cancel)
    {
        try
        {
            // Its own search (the advice's solver isn't safe to share across threads), to the same
            // depth as the advice's, so the reasons add up to the win chances on the panel.
            var why = MoveExplanation.From(Explainer.ExplainTop(state, shown, shown.Count, depth, cancel), state.Turn, labels);
            lock (_gate)
            {
                if (_lastAdvised == key) Show(() => sink.ShowExplanations(why), adds: true); // otherwise the game has moved on
            }
        }
        catch (Exception)
        {
            // The reasons are extra (or were cancelled): never let them replace the advice already on screen.
        }
    }
}
