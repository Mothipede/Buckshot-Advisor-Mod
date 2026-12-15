using BuckshotAdvisor.Core;

// Usage:
//   BuckshotAdvisor                 -> runs a built-in example
//   BuckshotAdvisor state.json      -> rates the moves for that state
//   type state.json | BuckshotAdvisor -   -> reads the state from standard input
//   add --realistic-dealer to model the game's own dealer AI instead of a worst-case dealer
// The JSON format is the same one the in-game bridge will send (see README.md).

bool realisticDealer = args.Contains("--realistic-dealer");
args = args.Where(a => a != "--realistic-dealer").ToArray();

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

var solver = new Solver { Dealer = realisticDealer ? DealerModel.Realistic : DealerModel.Perfect };
var sw = System.Diagnostics.Stopwatch.StartNew();
var moves = solver.Analyze(state);
sw.Stop();

Console.WriteLine(state.Turn == Side.Player ? "Your options, best first (chance you win):" : "Dealer's options, worst for you first (chance you win):");
foreach (var mv in moves)
    Console.WriteLine($"  {mv.WinChance,7:P1}  {mv.Move}");
Console.WriteLine($"\nLooked {solver.DepthReached} shot(s) ahead{(solver.Exact ? " (to the end of this load, exact)" : "")} in {sw.ElapsedMilliseconds} ms, {solver.Dealer.ToString().ToLower()} dealer.");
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
