using System.Collections.Concurrent;
using BuckshotAdvisor.Bench;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Cli;

// Usage (from the repository root, Release build recommended):
//   dotnet run -c Release --project BuckshotAdvisor/Bench -- success [--mode normal|don] [--matches N]
//        [--budget ms] [--threads N] [--seed N] [--player advisor|old|naive] [--cheat yes]
//     Plays N full matches with the advisor's pick on every move, against the dealer model.
//     "--player naive" is a baseline for comparison: no items, shoot the dealer when a live is at
//     least as likely as a blank, else yourself. "--player old" is the brain up to version 1.7.0.
//     "--cheat yes" plays with cheat mode on: the advisor
//     sees every shell and what the dealer has looked at.
//   dotnet run -c Release --project BuckshotAdvisor/Bench -- accuracy [--positions N] [--budget ms]
//        [--reference ms] [--mode normal|don] [--threads N] [--seed N] [--hard yes] [--compare ms]
//     Samples positions from simulated matches and compares the live pick (budget) with a deeper search.
//     "--hard yes" keeps only positions the live search can't solve to the end of the load in time.
//     "--compare ms" also rates a second live budget on the very same positions and reference; with
//     --hard, a position is hard when the smaller of the two budgets can't solve it.

// Read "--name value" pairs after the command.
var opts = new Dictionary<string, string>();
for (int i = 1; i + 1 < args.Length; i += 2) opts[args[i].TrimStart('-')] = args[i + 1];
// An integer option, or the fallback.
int Int(string name, int fallback) => opts.TryGetValue(name, out var v) && int.TryParse(v, out int n) ? n : fallback;
var mode = opts.GetValueOrDefault("mode", "normal") is "don" or "double" ? MatchMode.DoubleOrNothing : MatchMode.Normal;
int threads = Int("threads", Environment.ProcessorCount);
// Every parallel loop runs on at most that many threads.
var parallel = new ParallelOptions { MaxDegreeOfParallelism = threads };
bool naive = opts.GetValueOrDefault("player") == "naive", oldBrain = opts.GetValueOrDefault("player") == "old";
bool cheat = opts.GetValueOrDefault("cheat") == "yes";
int seed = Int("seed", 1);

// Run the chosen benchmark.
switch (args.FirstOrDefault())
{
    case "success": return Success(Int("matches", 2000), Int("budget", LiveMode.SolveBudgetMs));
    case "accuracy": return Accuracy(Int("positions", 1000), Int("budget", LiveMode.SolveBudgetMs), Int("reference", 20000), opts.GetValueOrDefault("hard") == "yes", Int("compare", 0));
    default:
        Console.Error.WriteLine("Usage: Bench success|accuracy [options]  (see Bench/Program.cs)");
        return 1;
}

// Plays the matches in parallel (each with its own seeded dice) and prints the share won, with each
// round's wins per attempt.
int Success(int matches, int budgetMs)
{
    // One result per match, filled in by the parallel loop.
    var results = new MatchResult[matches];
    int done = 0;
    var clock = System.Diagnostics.Stopwatch.StartNew();
    Parallel.For(0, matches, parallel, i =>
    {
        // Each match gets its own seeded random numbers, so a run can be repeated.
        Func<GameState, Move> player = naive ? MatchSimulator.NaivePick : v =>
        {
            if (oldBrain) v.RealDealer = false;
            return MatchSimulator.AdvisorPick(v, budgetMs);
        };
        var sim = new MatchSimulator(new Random(Seeds.Match(seed, i)), player, cheat: cheat);
        results[i] = sim.Play(mode);
        int d = Interlocked.Increment(ref done);
        if (d % 50 == 0) Console.Error.WriteLine($"{d}/{matches} matches, {clock.Elapsed:hh\\:mm\\:ss}");
    });

    // Print the totals, then each round's win rate.
    int won = results.Count(r => r.Won);
    Console.WriteLine($"Mode: {mode}, {matches} matches, {(naive ? "naive player" : $"{(oldBrain ? "old brain" : "advisor")}, budget {budgetMs} ms")}{(cheat ? ", cheat mode" : "")}, seed {seed}");
    Console.WriteLine($"Matches won: {won} = {Stats.Format(won, matches)}");
    for (int r = 0; r < 3; r++)
    {
        int tries = results.Sum(x => x.RoundAttempts[r]);
        int wins = results.Sum(x => x.RoundWins[r]);
        if (tries > 0) Console.WriteLine($"  Round {r + 1}: won {wins} of {tries} attempts = {Stats.Format(wins, tries)}");
    }
    Console.WriteLine($"Player moves: {results.Sum(r => r.PlayerMoves)}, time {clock.Elapsed:hh\\:mm\\:ss}");
    return 0;
}

// Rates the live pick on positions from simulated matches against a deeper search, and prints how
// often it is the best move and what it costs when it isn't.
int Accuracy(int positions, int budgetMs, int referenceMs, bool hardOnly, int compareMs)
{
    // The live budget, plus a second one to compare when asked.
    int[] budgets = compareMs > 0 ? [budgetMs, compareMs] : [budgetMs];
    int probeMs = budgets.Min();
    // 1. Real-looking positions: those the player meets in simulated matches (a quick advisor plays them,
    //    which reaches the same kind of positions), one in every few taken so matches aren't over-represented.
    //    With --hard, only positions the live search can't solve to the end of the load in its budget.
    var sample = new List<GameState>();
    int batch = hardOnly ? threads * 4 : 1;
    for (int first = 0; sample.Count < positions; first += batch)
    {
        // Matches are independent; with --hard, play a batch at once, since hard positions are rare.
        var candidates = new ConcurrentBag<(int Match, int Index, GameState View)>();
        Parallel.For(first, first + batch, parallel, match =>
        {
            var pick = new Random(Seeds.Match(seed, match, salt: 7));
            int index = 0;
            var sim = new MatchSimulator(new Random(Seeds.Match(seed, match)), v => MatchSimulator.AdvisorPick(v, 30),
                view =>
                {
                    index++;
                    if (hardOnly ? view.Remaining >= 5 : pick.NextDouble() < 0.2) candidates.Add((match, index, view));
                });
            sim.Play(mode);
        });
        // Back in match order, so a run is repeatable.
        var ordered = candidates.OrderBy(c => c.Match).ThenBy(c => c.Index).Select(c => c.View).ToList();
        if (hardOnly)
        {
            var hard = new bool[ordered.Count];
            Parallel.For(0, ordered.Count, parallel, i =>
            {
                var probe = new Solver();
                probe.Analyze(ordered[i].Clone(), probeMs);
                hard[i] = !probe.Exact;
            });
            ordered = ordered.Where((_, i) => hard[i]).ToList();
            Console.Error.WriteLine($"{sample.Count + ordered.Count} hard positions found after {first + batch} matches");
        }
        sample.AddRange(ordered.Take(positions - sample.Count));
    }

    // 2. The live pick against the reference: a deeper search, or the live search itself where that one was
    //    exact (a deeper search stops at the same, exact answer). The reference's best move is the one with
    //    the highest win chance; the live pick counts as right when its reference win chance is within
    //    Solver.TieMargin of that (closer than the search can tell apart).
    var rows = new ConcurrentBag<(int Budget, double Lost, bool LiveExact, bool RefExact)>();
    int done = 0;
    var clock = System.Diagnostics.Stopwatch.StartNew();
    Parallel.For(0, sample.Count, parallel, i =>
    {
        // Run the live search at each budget.
        var s = sample[i];
        var lives = budgets.Select(b =>
        {
            var live = new Solver();
            var moves = live.Analyze(s.Clone(), b);
            return (Budget: b, Solver: live, Moves: moves, Pick: Recommender.Rank(s, moves)[0].Move);
        }).ToList();
        // An exact live search is its own reference; otherwise one deeper search serves every budget.
        var exact = lives.FirstOrDefault(l => l.Solver.Exact);
        var reference = exact.Solver;
        var refMoves = exact.Moves;
        if (reference == null)
        {
            reference = new Solver();
            refMoves = reference.Analyze(s.Clone(), referenceMs);
        }
        // Best win chance on offer, by the reference.
        double top = refMoves.Max(m => m.WinChance);
        foreach (var l in lives)
        {
            // The live pick's win chance by the reference.
            int at = refMoves.FindIndex(m => m.Move == l.Pick);
            double mine = at >= 0 ? refMoves[at].WinChance : Stats.ValueAfter(reference, s, l.Pick);
            rows.Add((l.Budget, Math.Max(0, top - mine), l.Solver.Exact, reference.Exact));
        }
        int d = Interlocked.Increment(ref done);
        if (d % 50 == 0) Console.Error.WriteLine($"{d}/{sample.Count} positions, {clock.Elapsed:hh\\:mm\\:ss}");
    });

    // Print a summary for each budget.
    foreach (int budget in budgets)
    {
        var all = rows.Where(r => r.Budget == budget).Select(r => (r.Lost, r.LiveExact, r.RefExact)).ToList();
        int n = all.Count;
        bool Right((double Lost, bool, bool) r) => r.Lost <= Solver.TieMargin;
        Console.WriteLine($"Mode: {mode}, {n} {(hardOnly ? "hard " : "")}positions, live budget {budget} ms, reference {referenceMs} ms, seed {seed}");
        Console.WriteLine($"Live search solved to the end of the load: {all.Count(r => r.LiveExact)} of {n}; reference exact: {all.Count(r => r.RefExact)} of {n}");
        Console.WriteLine($"Picks the reference's best move (within {Solver.TieMargin * 100:0.0} points): {Stats.Format(all.Count(Right), n)}");
        Console.WriteLine($"Picks exactly the top-scoring move: {Stats.Format(all.Count(r => r.Lost <= 1e-9), n)}");
        Console.WriteLine($"Average win chance lost, all positions: {all.Average(r => r.Lost) * 100:0.000} points");
        var misses = all.Where(r => !Right(r)).ToList();
        if (misses.Count > 0)
            Console.WriteLine($"Average win chance lost when it differs: {misses.Average(r => r.Lost) * 100:0.00} points (max {misses.Max(r => r.Lost) * 100:0.00})");
        Console.WriteLine();
    }
    Console.WriteLine($"Time {clock.Elapsed:hh\\:mm\\:ss}");
    return 0;
}

static class Stats
{
    /// <summary>"81.2 % (95 % CI 79.5-82.8 %)", Wilson score interval.</summary>
    public static string Format(int k, int n)
    {
        // Wilson score interval at 95%.
        double p = (double)k / n, z = 1.96;
        double centre = (p + z * z / (2 * n)) / (1 + z * z / n);
        double half = z * Math.Sqrt(p * (1 - p) / n + z * z / (4.0 * n * n)) / (1 + z * z / n);
        return $"{p * 100:0.0} % (95 % CI {(centre - half) * 100:0.0}-{(centre + half) * 100:0.0} %)";
    }

    /// <summary>The value of a move under a finished search, when it wasn't one of the root moves listed.</summary>
    public static double ValueAfter(Solver solver, GameState s, Move m) =>
        Rules.Apply(s, m).Sum(o => o.P * solver.ValueOf(o.S.Clone()));
}

static class Seeds
{
    /// <summary>
    /// The dice seed for one match of a run. Plain arithmetic, not HashCode.Combine: that one is salted
    /// afresh in every process, so the same --seed would deal different matches on each run.
    /// A non-zero <paramref name="salt"/> gives the same match a second, separate stream of dice.
    /// </summary>
    public static int Match(int seed, int match, int salt = 0) => unchecked((seed * 1_000_003 + match) * 31 + salt);
}
