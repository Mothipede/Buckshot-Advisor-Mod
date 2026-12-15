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
//                                            -> advice while you play (console + overlay window)
//   BuckshotAdvisor session [--game-pid N]   -> what the game starts: overlay only, ends with the game
//   BuckshotAdvisor simulate script.jsonl [--port N] [--delay ms]
//                                            -> plays a recorded game into `live` (no game needed)

// After the command: "--port 123" / "--delay 50" options, "--no-overlay" style flags, and
// everything else in order.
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
string? Option(string name) => options.GetValueOrDefault(name);
int port = int.TryParse(Option("--port"), out int p) ? p : BridgeListener.DefaultPort;

// Double-clicked in Explorer: nobody can type a command, so run the setup instead of the example.
if (args.Length == 0 && Native.OwnsConsoleAlone()) return SetupCommand.Run();

switch (args.FirstOrDefault())
{
    case "install": return InstallCommands.Install(positional.FirstOrDefault(), autostart: !flags.Contains("--no-autostart"));
    case "session":
        return await GameSession.RunAsync(int.TryParse(Option("--game-pid"), out int pid) ? pid : null, port);
    case "uninstall": return InstallCommands.Uninstall(positional.FirstOrDefault());
    case "live": return await LiveMode.RunAsync(port, overlay: !flags.Contains("--no-overlay"));
    case "simulate":
        if (positional.FirstOrDefault() is not { } script)
        {
            Console.Error.WriteLine("Usage: BuckshotAdvisor simulate script.jsonl [--port N] [--delay ms]");
            return 1;
        }
        int delay = int.TryParse(Option("--delay"), out int d) ? d : 400;
        return await SimulateCommand.RunAsync(script, port, delay);
}

string json = args.Length switch
{
    0 => Example,
    _ when args[0] == "-" => Console.In.ReadToEnd(),
    _ => File.ReadAllText(args[0]),
};

GameState state;
try { state = StateDto.Parse(json); }
catch (Exception e)
{
    Console.Error.WriteLine($"Couldn't read the game state: {e.Message}");
    return 1;
}

if (args.Length == 0) Console.WriteLine("No state file given, using the built-in example:\n" + Example);

Console.WriteLine($"Shells left: {state.Live} live, {state.Blank} blank. Chance the chambered shell is live: {state.ChanceCurrentLive():P0}");
Console.WriteLine($"HP: you {state.PlayerHp}, dealer {state.DealerHp} (max {state.MaxHp}). Turn: {state.Turn}\n");

var solver = new Solver();
var sw = System.Diagnostics.Stopwatch.StartNew();
var moves = solver.Analyze(state);
sw.Stop();

Console.WriteLine(state.Turn == Side.Player ? "Your options, best first (chance you win):" : "Dealer's options, worst for you first (chance you win):");
foreach (var mv in moves)
    Console.WriteLine($"  {mv.WinChance,7:P1}  {mv.Move}");
Console.WriteLine($"\nLooked {solver.DepthReached} shot(s) ahead{(solver.Exact ? " (to the end of this load, exact)" : "")} in {sw.ElapsedMilliseconds} ms.");
return 0;

public partial class Program
{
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
