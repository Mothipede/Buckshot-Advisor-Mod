using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

// Usage:
//   BuckshotAdvisor                          -> runs a built-in example
//   BuckshotAdvisor state.json               -> rates the moves for that state
//   type state.json | BuckshotAdvisor -      -> reads the state from standard input
//   (double-clicked, no command)             -> setup: install / update / uninstall, with prompts
//   BuckshotAdvisor install [gameFolder] [--no-autostart]
//                                            -> puts the bridge into the game; the game then starts
//                                               the advisor itself (unless --no-autostart)
//   BuckshotAdvisor uninstall [gameFolder]   -> takes it out again
//   BuckshotAdvisor live [--port N] [--no-overlay]
//                                            -> advice while you play (console and overlay window)
//   BuckshotAdvisor session [--game-pid N]   -> what the game starts: overlay only, ends with the game
//   BuckshotAdvisor simulate script.jsonl [--port N] [--delay ms]
//                                            -> plays a recorded game into `live` (no game needed)
//   BuckshotAdvisor brain [new|old]          -> which brain gives the advice; without a name, tells which
//   add --worst-case-dealer to rate moves against a perfect dealer instead of the game's dealer AI

// After the command: "--port 123" / "--delay 50" options, "--no-overlay" style flags, and
// everything else in order.
// Options that take a value after them.
string[] valueOptions = ["--port", "--delay", "--game-pid"];
var options = new Dictionary<string, string>();
var flags = new HashSet<string>();
var positional = new List<string>();
for (int i = 1; i < args.Length; i++)
{
    if (valueOptions.Contains(args[i]) && i + 1 < args.Length) options[args[i]] = args[++i];
    else if (args[i].StartsWith("--")) flags.Add(args[i]);
    else positional.Add(args[i]);
}
// Reads an option's value, or null.
string? Option(string name) => options.GetValueOrDefault(name);
// The bridge port, or the default one.
int port = int.TryParse(Option("--port"), out int p) ? p : BridgeListener.DefaultPort;

// Double-clicked in Explorer: nobody can type a command, so run the setup instead of the example.
if (args.Length == 0 && Native.OwnsConsoleAlone()) return SetupCommand.Run();

// Commands: each runs and returns its exit code.
switch (args.FirstOrDefault())
{
    case "install": return InstallCommands.Install(positional.FirstOrDefault(), autostart: !flags.Contains("--no-autostart"));
    case "session":
        return await GameSession.RunAsync(int.TryParse(Option("--game-pid"), out int pid) ? pid : null, port);
    case "uninstall": return InstallCommands.Uninstall(positional.FirstOrDefault());
    case "live": return await LiveMode.RunAsync(port, overlay: !flags.Contains("--no-overlay"));
    case "brain": return SetupCommand.Brain(positional.FirstOrDefault());
    case "simulate":
        if (positional.FirstOrDefault() is not { } script)
        {
            Console.Error.WriteLine("Usage: BuckshotAdvisor simulate script.jsonl [--port N] [--delay ms]");
            return 1;
        }
        int delay = int.TryParse(Option("--delay"), out int d) && d >= 0 ? d : 400;
        return await SimulateCommand.RunAsync(script, port, delay);
    case "help" or "--help" or "-h" or "/?":
        Console.WriteLine(Usage);
        return 0;
}

// No command: rate the moves of a state file (or the example).
bool worstCaseDealer = args.Contains("--worst-case-dealer");
args = args.Where(a => a != "--worst-case-dealer").ToArray();

// Where the state JSON comes from. Anything else that isn't a file is a mistyped command.
if (args.Length > 0 && args[0] != "-" && !File.Exists(args[0]))
{
    Console.Error.WriteLine($"\"{args[0]}\" isn't a command or a state file.\n");
    Console.Error.WriteLine(Usage);
    return 1;
}
GameState state;
try
{
    string json = args.Length switch
    {
        0 => Example,
        _ when args[0] == "-" => Console.In.ReadToEnd(),
        _ => File.ReadAllText(args[0]),
    };
    // Turn the JSON into a game state.
    state = StateDto.Parse(json);
}
catch (Exception e)
{
    Console.Error.WriteLine($"Couldn't read the game state: {e.Message}");
    return 1;
}

if (args.Length == 0) Console.WriteLine("No state file given, using the built-in example:\n" + Example);

// Print what the player can see.
Console.WriteLine($"Shells left: {state.Live} live, {state.Blank} blank. Chance the chambered shell is live: {state.ChanceCurrentLive():P0}");
Console.WriteLine($"HP: you {state.PlayerHp}, dealer {state.DealerHp} (max {state.MaxHp}). Turn: {state.Turn}\n");

// Solve with the chosen dealer model and time it.
var solver = new Solver { Dealer = worstCaseDealer ? DealerModel.Perfect : DealerModel.Realistic };
var sw = System.Diagnostics.Stopwatch.StartNew();
var moves = solver.Analyze(state);
sw.Stop();

// Nothing to decide.
if (moves.Count == 0)
{
    Console.WriteLine(state.Remaining == 0 ? "The shotgun is empty: nothing to decide until the reload." : "The round is over: nothing to decide.");
    return 0;
}

// Print the moves, best first.
Console.WriteLine(state.Turn == Side.Player ? "Your options, best first (chance you win):" : "Dealer's options, worst for you first (chance you win):");
foreach (var mv in Recommender.Rank(state, moves))
    Console.WriteLine($"  {Percent(mv.WinChance),7}  {Recommender.Describe(mv.Move, state.Turn)}");
Console.WriteLine($"\nLooked {solver.DepthReached} shot(s) ahead{(solver.Exact ? " (to the end of this load, exact)" : "")} in {sw.ElapsedMilliseconds} ms, {(worstCaseDealer ? "worst-case" : "game-like")} dealer.");
return 0;

/// <summary>Helpers for the console output above; partial because the top-level statements are its Main.</summary>
public partial class Program
{
    /// <summary>One decimal, but never rounds up to 100% (or down to 0%) unless it really is certain.</summary>
    static string Percent(double p) =>
        p >= 1 ? "100 %" : p <= 0 ? "0 %" : $"{Math.Clamp(Math.Round(p * 100, 1), 0.1, 99.9):0.0} %";

    const string Usage = """
    Usage:
      BuckshotAdvisor                          rates the moves of a built-in example
      BuckshotAdvisor state.json               rates the moves for that state (- reads standard input)
      BuckshotAdvisor install [gameFolder] [--no-autostart]
                                               puts the bridge into the game
      BuckshotAdvisor uninstall [gameFolder]   takes it out again
      BuckshotAdvisor live [--port N] [--no-overlay]
                                               advice while you play
      BuckshotAdvisor simulate script.jsonl [--port N] [--delay ms]
                                               plays a recorded game into `live`
      BuckshotAdvisor brain [new|old]          which brain gives the advice (old: the one up to 1.7.0)
      Add --worst-case-dealer to rate moves against a perfect dealer.
    """;

    const string Example = """
    {
      "live": 2, "blank": 2,
      "playerHp": 2, "dealerHp": 3, "maxHp": 4,
      "playerItems": { "MagnifyingGlass": 1, "Handsaw": 1, "Beer": 1 },
      "dealerItems": { "Cigarettes": 1, "Handcuffs": 1 },
      "turn": "Player"
    }
    """;
}
