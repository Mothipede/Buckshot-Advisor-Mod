namespace BuckshotAdvisor.Core;

/// <summary>One way a move can turn out, as the player reads it, with the player's win chance after it.</summary>
public sealed record ExplanationBranch(double Probability, string Description, double WinChance);

/// <summary>Why a move is worth what it is: its outcomes, their odds, and a short plain summary.</summary>
public sealed record Explanation(Move Move, double WinChance, IReadOnlyList<ExplanationBranch> Branches, IReadOnlyList<string> Lines);

/// <summary>
/// Explains a move by playing it out one step: every outcome from <see cref="Rules.Apply"/> is
/// rated with the solver, and outcomes that look the same to a player (e.g. "the shell was live")
/// are merged. Win chances are always the player's.
/// </summary>
public static class Explainer
{
    // Explains a move with a short search for each outcome.
    public static Explanation Explain(GameState state, Solver solver, Move move, int timeBudgetMs = 300) =>
        Explain(state, move, child => ValueOf(child, solver, timeBudgetMs));

    /// <summary>
    /// Explains <paramref name="move"/> with each outcome valued as the search that rated the move
    /// valued it: <paramref name="solver"/> has just analysed <paramref name="state"/> to
    /// <paramref name="depth"/> shots ahead, so the outcomes add up to the move's own win chance.
    /// </summary>
    private static Explanation ExplainAtDepth(GameState state, Solver solver, Move move, int depth)
    {
        int next = move.Kind == MoveKind.UseItem ? depth : depth - 1; // as the search counts shots
        return Explain(state, move, child => SettledValue(child) ?? (next <= 0 ? Solver.Heuristic(child) : solver.ValueOf(child.Clone(), next)));
    }

    private static Explanation Explain(GameState state, Move move, Func<GameState, double> valueOf)
    {
        // Work on a normalised copy so the caller's state is untouched.
        var s = state.Clone();
        s.Normalize();

        // Merge outcomes by what they look like, keeping first-seen order.
        var groups = new List<(string? Label, string Effect, double P, double Weighted)>();
        var outcomes = Rules.Apply(s, move);
        for (int b = 0; b < outcomes.Count; b++)
        {
            var (p, child) = outcomes[b];
            // Skip outcomes that can't happen.
            if (p <= 0) continue;
            // How this outcome reads, and what it's worth to the player.
            var (label, effect) = Outcome(s, move, child, b);
            double win = valueOf(child);
            // Add it to a matching group, or start a new one.
            int i = groups.FindIndex(g => g.Label == label && g.Effect == effect);
            if (i < 0) groups.Add((label, effect, p, p * win));
            else groups[i] = (label, effect, groups[i].P + p, groups[i].Weighted + p * win);
        }

        var branches = new List<ExplanationBranch>();
        var parts = new List<string>();
        double total = 0;
        foreach (var g in groups)
        {
            // Average win chance within the group.
            double win = g.Weighted / g.P;
            total += g.Weighted;
            // Text for the panel: "Live (50%): ..." or just the effect when there's no label.
            string text = g.Label == null ? Cap(g.Effect) : $"{g.Label} ({Pct(g.P)}): {g.Effect}";
            branches.Add(new ExplanationBranch(g.P, text, win));
            parts.Add(g.Label == null
                ? $"{g.Effect}, then you win {Pct(win)}"
                : $"{Pct(g.P)} {g.Label.ToLowerInvariant()} → {g.Effect}, then you win {Pct(win)}");
        }

        var lines = new List<string>();
        // One summary line, then the "why it's sure" and "what they hold" lines when they apply.
        string summary = $"{MoveName(move, s.Turn)}: {string.Join("; ", parts)}.";
        if (groups.Count > 1) summary += $" Overall you win {Pct(total)}.";
        lines.Add(summary);
        if (SureLine(s, total) is { } sure) lines.Add(sure);
        if (OpponentItemsLine(s) is { } items) lines.Add(items);

        return new Explanation(move, total, branches, lines);
    }

    /// <summary>
    /// Why a sure result is sure. A certain win or loss can only come from someone running out of HP
    /// in this load (the score at the end of a load is never 0 or 1), whatever the shells and the
    /// dealer's choices turn out to be.
    /// </summary>
    private static string? SureLine(GameState s, double total)
    {
        // e.g. "3 of 5 shells are live".
        string shells = $"{s.Live} of {s.Remaining} shells are live";
        if (total >= 1 - 1e-9)
            return $"This can't lose: the dealer is on {s.DealerHp} HP and {shells}, so however the shells and his choices fall, he runs out of HP before you lose your {s.PlayerHp}.";
        if (total <= 1e-9)
            return $"Nothing wins here: you're on {s.PlayerHp} HP and {shells}, so however the shells fall, you run out of HP first.";
        return null;
    }

    /// <summary>Explains the first <paramref name="count"/> moves of a ranking, each outcome searched on its own.</summary>
    public static IReadOnlyList<Explanation> ExplainTop(GameState state, Solver solver, IReadOnlyList<MoveValue> ranked, int count = 3, int timeBudgetMs = 300) =>
        ranked.Take(count).Select(m => Explain(state, solver, m.Move, timeBudgetMs)).ToList();

    /// <summary>
    /// Explains the first <paramref name="count"/> moves of a ranking made by a search that reached
    /// <paramref name="depth"/> shots ahead: one search of <paramref name="state"/> to that same depth,
    /// then every outcome valued from it. The outcomes then add up to the win chance the advice
    /// shows, instead of each getting a short search of its own that can disagree with it.
    /// </summary>
    public static IReadOnlyList<Explanation> ExplainTop(GameState state, IReadOnlyList<MoveValue> ranked, int count, int depth, CancellationToken cancel = default)
    {
        // Search the position once to the given depth, then value every outcome from that search.
        // Cancelling stops the search where it is: the game has moved on and the reasons are stale.
        var solver = new Solver();
        using var stop = cancel.Register(solver.Stop);
        var s = state.Clone();
        s.Normalize();
        solver.Analyze(s.Clone(), depth: Math.Max(1, depth));
        cancel.ThrowIfCancellationRequested();
        var why = ranked.Take(count).Select(m => ExplainAtDepth(s, solver, m.Move, solver.DepthReached)).ToList();
        cancel.ThrowIfCancellationRequested();
        return why;
    }

    /// <summary>The win chance of a position that needs no search: someone is out of HP, or the gun is empty.</summary>
    private static double? SettledValue(GameState child) =>
        child.PlayerHp <= 0 ? 0 : child.DealerHp <= 0 ? 1 : child.Remaining == 0 ? Solver.Heuristic(child) : null;

    /// <summary>The player's win chance from a position, as the solver rates it.</summary>
    private static double ValueOf(GameState child, Solver solver, int timeBudgetMs)
    {
        // Someone is dead or the gun is empty: no search needed.
        if (SettledValue(child) is { } settled) return settled;
        // ValueOf follows the solver's dealer model: with the game-like dealer, a dealer turn is worth
        // the average over what it would do, not its best move.
        solver.Analyze(child.Clone(), timeBudgetMs);
        return solver.ValueOf(child.Clone());
    }

    // ----- wording -----

    /// <summary>How outcome number <paramref name="branch"/> of <see cref="Rules.Apply"/> reads.</summary>
    private static (string? Label, string Effect) Outcome(GameState s, Move m, GameState n, int branch)
    {
        // me = whoever is moving.
        var me = s.Turn;
        // A shot: say who got hit and whose turn it is next.
        if (m.Kind != MoveKind.UseItem)
        {
            var target = m.Kind == MoveKind.ShootSelf ? me : Rules.Other(me);
            bool live = FiredLive(s, n);
            bool saw = m.WithSaw || s.SawActive;
            var said = new List<string>();
            if (live)
            {
                said.Add($"{Who(target)} {(target == Side.Player ? "lose" : "loses")} {(saw ? 2 : 1)} HP{(saw ? " (the saw doubles it)" : "")}");
                // The shot ended the match: say who won.
                if (GameOver(n) is { } end) return ("Live", $"{said[0]}: {end}");
            }
            else if (saw) said.Add("the saw is wasted");
            said.Add(TurnText(me, target, live, n));
            return (live ? "Live" : "Blank", string.Join(", ", said));
        }

        // Adrenaline: describe the stolen item's effect.
        if (m.Item == Item.Adrenaline)
        {
            var (label, effect) = ItemOutcome(m.Stolen!.Value, s, n, branch);
            return (label, $"steal {Name(m.Stolen.Value)}: {effect}");
        }
        return ItemOutcome(m.Item!.Value, s, n, branch);
    }

    private static (string? Label, string Effect) ItemOutcome(Item item, GameState s, GameState n, int branch)
    {
        // "you see" or "dealer sees", depending on who moved.
        var me = s.Turn;
        string see = me == Side.Player ? "you see" : "dealer sees";
        switch (item)
        {
            case Item.MagnifyingGlass:
                bool live = n.Known[0] == ShellKnowledge.Live;
                return (live ? "Live" : "Blank", $"{see} the shell is {(live ? "live" : "blank")}");
            case Item.Beer:
                bool ejectedLive = FiredLive(s, n);
                return (ejectedLive ? "Live" : "Blank", $"ejects a {(ejectedLive ? "live" : "blank")} shell");
            case Item.Cigarettes:
                return (null, HealText(me, s, n, "gain"));
            case Item.ExpiredMedicine:
            {
                // Rules.Apply lists the heal first, then the loss. Say what each really does to the
                // HP: a heal at full HP or with the wire cut changes nothing (used to keep it from
                // being stolen, or stolen to keep it from the dealer).
                bool healBranch = branch == 0;
                string text = healBranch
                    ? HealText(me, s, n, "heal")
                    : $"{Who(me)} {(me == Side.Player ? "lose" : "loses")} {s.HpOf(me) - n.HpOf(me)} HP";
                if (GameOver(n) is { } end) text += $": {end}";
                return (healBranch ? "Healed" : "Hurt", text);
            }
            case Item.BurnerPhone:
                // Find the later shell the phone revealed.
                for (int i = 1; i < n.Known.Length && i < s.Known.Length; i++)
                    if (n.Known[i] != s.Known[i])
                    {
                        bool l = n.Known[i] == ShellKnowledge.Live;
                        return (l ? "Live" : "Blank", $"{see} a later shell is {(l ? "live" : "blank")}");
                    }
                return ("Nothing new", "it shows a shell already known");
            case Item.Inverter:
                return (null, $"the chambered shell flips, now {Pct(n.ChanceCurrentLive())} live");
            case Item.Handsaw:
                return (null, "the next shot does double damage");
            case Item.Handcuffs:
                return (null, $"{Who(Rules.Other(me))} {(me == Side.Player ? "skips his" : "skip your")} next turn");
            default:
                return (null, $"uses {Name(item)}");
        }
    }

    /// <summary>"you heal 2 HP" (with <paramref name="verb"/>), or why a heal gained nothing.</summary>
    private static string HealText(Side me, GameState s, GameState n, string verb)
    {
        int gained = n.HpOf(me) - s.HpOf(me);
        if (gained > 0) return $"{Who(me)} {(me == Side.Player ? verb : verb + "s")} {gained} HP";
        string why = s.CannotHeal(me) ? "the wire is cut" : "already at full HP";
        return $"{Who(me)} {(me == Side.Player ? "gain" : "gains")} nothing ({why})";
    }

    /// <summary>
    /// Whether the chambered shell that left the gun was live. Live/Blank count real types, except
    /// after an inverter on an unknown shell, where they still count its original (opposite) type.
    /// </summary>
    private static bool FiredLive(GameState before, GameState after) =>
        before.CurrentInverted && before.Known[0] == ShellKnowledge.Unknown
            ? after.Blank < before.Blank
            : after.Live < before.Live;

    private static string TurnText(Side me, Side target, bool live, GameState n)
    {
        // The last shell: the gun is reloaded and the player always starts the new load (cuffs cleared).
        if (n.Remaining == 0) return "the gun is reloaded, you go first";
        // The turn passed.
        if (n.Turn != me) return n.Turn == Side.Player ? "your turn" : "dealer's turn";
        // A blank at yourself keeps the turn.
        if (!live && target == me) return me == Side.Player ? "you keep the turn" : "dealer keeps the turn";
        // Otherwise the other side was cuffed.
        return me == Side.Player ? "dealer is cuffed and skips a turn, you go again" : "you're cuffed and skip a turn, dealer goes again";
    }

    // Who won, or null while the match goes on.
    private static string? GameOver(GameState n) =>
        n.PlayerHp <= 0 ? "the dealer wins" : n.DealerHp <= 0 ? "you win" : null;

    // The move's name, worded for whoever is moving.
    private static string MoveName(Move m, Side turn)
    {
        string name = Recommender.Describe(m, turn);
        if (turn == Side.Player) return name.Replace("the opponent", "the dealer");
        name = name.Replace("the opponent", "you").Replace("yourself", "himself");
        return "Dealer: " + char.ToLowerInvariant(name[0]) + name[1..];
    }

    // "Dealer holds ..." line, or null when the other side has no items.
    private static string? OpponentItemsLine(GameState s)
    {
        var other = Rules.Other(s.Turn);
        var held = Enumerable.Range(0, GameState.ItemKinds).Where(i => s.ItemsOf(other)[i] > 0).Select(i => Name((Item)i)).ToList();
        if (held.Count == 0) return null;
        return other == Side.Dealer
            ? $"Dealer holds {string.Join(", ", held)}: the odds assume he uses them at his best."
            : $"You hold {string.Join(", ", held)}: the odds assume you use them at your best.";
    }

    // Small wording helpers.
    private static string Who(Side side) => side == Side.Player ? "you" : "dealer";
    private static string Name(Item item) => Recommender.Name(item);
    private static string Pct(double p) => Odds.Exact(p);
    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
