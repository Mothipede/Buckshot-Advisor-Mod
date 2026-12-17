using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// Counts, over one match, how often the player's next action was the advised move's first step,
/// and the lucky and unlucky breaks on both sides. <see cref="Take()"/> words it and starts over.
/// Each advised move is also kept for the detailed stats window (<see cref="MatchStats"/>), only
/// until the match ends: a few short records, never saved anywhere.
/// </summary>
public sealed class MatchRecap
{
    private string[]? _expected; // the advised move's possible first steps, until the player acts
    private int _advised, _followed, _lucky, _unlucky, _dealerLucky, _dealerUnlucky;
    private bool _cheated; // cheat mode was on at some point in this match
    private bool _cheatOn; // cheat mode is on now, so the next match starts with it
    private bool _blind;   // blind mode is on now, for each move's line in the stats
    private string _expectedLabel = ""; // the advice as the panel worded it
    private double _expectedChance;     // and its win chance
    private readonly List<Row> _moves = [];

    /// <summary>A move of <see cref="MatchStats"/> still being filled in: its After comes with the next advice or the round's end.</summary>
    private sealed class Row(string advice, bool followed, double before, bool blind)
    {
        public double? After;
        public readonly List<string> Luck = []; // in the order it came
        public MoveStat ToStat() => new(advice, followed, before, After ?? before, LuckText(Luck), blind);
    }

    /// <summary>
    /// The luck after a move, each kind once in the order it first came, with a count when it came
    /// more than once: "Unlucky, Dealer lucky x3". Null for none.
    /// </summary>
    public static string? LuckText(IReadOnlyList<string> luck) => luck.Count == 0 ? null
        : string.Join(", ", luck.GroupBy(l => l).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key));

    /// <summary>
    /// The advice now on screen. With <paramref name="eitherShot"/> ("Shoot yourself / the dealer")
    /// a shot at either side counts as following it. <paramref name="label"/> and
    /// <paramref name="winChance"/> are the best move as the panel shows it, for the detailed stats;
    /// the chance also closes the move before, if it is still open.
    /// </summary>
    public void OnAdvice(Move move, bool eitherShot = false, string label = "", double winChance = 0)
    {
        _expectedLabel = label;
        _expectedChance = winChance;
        if (_moves.Count > 0 && _moves[^1].After == null) _moves[^1].After = winChance;
        _expected = FirstSteps(move, eitherShot);
    }

    private static string[] FirstSteps(Move move, bool eitherShot) => eitherShot ? [Shot(Side.Player), Shot(Side.Dealer)] : move switch
    {
        { Kind: MoveKind.UseItem, Item: Item.Adrenaline } => [Steal(move.Stolen)],
        { Kind: MoveKind.UseItem } => [Step(move.Item)],
        { WithSmoke: true } => [Step(Item.Cigarettes)],
        { WithCuffs: true, WithSaw: true } => [Step(Item.Handcuffs), Step(Item.Handsaw)],
        { WithCuffs: true } => [Step(Item.Handcuffs)],
        { WithSaw: true } => [Step(Item.Handsaw)],
        _ => [Shot(move.Kind == MoveKind.ShootOpponent ? Side.Dealer : Side.Player)],
    };

    /// <summary>The player's first action after advice counts as followed or not.</summary>
    public void OnAction(BridgeMessage message)
    {
        string? step = message switch
        {
            ShotMessage { Shooter: Side.Player } shot => Shot(shot.Target),
            ItemMessage { By: Side.Player, Item: Item.Adrenaline } item => Steal(item.Stolen), // the advised item, not just any steal
            ItemMessage { By: Side.Player } item => Step(item.Item),
            _ => null,
        };
        if (step == null || _expected == null) return;
        _advised++;
        bool followed = _expected.Contains(step);
        if (followed) _followed++;
        if (_moves.Count > 0 && _moves[^1].After == null) _moves[^1].After = _expectedChance; // no new advice in between
        _moves.Add(new Row(_expectedLabel, followed, _expectedChance, _blind));
        _expected = null;
    }

    /// <summary>Blind mode was turned on or off: the moves played from now on say so in the stats. It carries over to the next match.</summary>
    public void OnBlind(bool on) => _blind = on;

    /// <summary>Cheat mode was switched on or off. A match played with it on for any time says so.</summary>
    public void OnCheat(bool on)
    {
        _cheatOn = on;
        _cheated |= on;
    }

    /// <summary>
    /// The round is over: won (the dealer is down) or not (the player is). The open move's chance
    /// ends at 1 or 0 there, so a death after a good move shows as the loss it was.
    /// </summary>
    public void OnRoundEnd(bool won)
    {
        if (_moves.Count > 0 && _moves[^1].After == null) _moves[^1].After = won ? 1 : 0;
        _expected = null;
    }

    public void OnLuck(string word)
    {
        // The luck belongs to the move it came after (the player's shot, or the dealer's turn after it).
        if (_moves.Count > 0 && _moves[^1].After == null) _moves[^1].Luck.Add(LuckLabel(word));
        switch (word)
        {
            case LiveMode.LuckyStatus: _lucky++; break;
            case LiveMode.UnluckyStatus: _unlucky++; break;
            case LiveMode.DealerLuckyStatus: _dealerLucky++; break;
            case LiveMode.DealerUnluckyStatus: _dealerUnlucky++; break;
        }
    }

    /// <summary>The recap line, or null when nothing was counted; either way the count starts over.</summary>
    public string? Take() => Take(out _);

    /// <summary>
    /// The recap line, and the match's moves for the detailed stats window (null when no advised
    /// move was played); either way the count starts over.
    /// </summary>
    public string? Take(out MatchStats? stats)
    {
        stats = _moves.Count > 0 ? new MatchStats(_moves.Select(m => m.ToStat()).ToArray()) : null;
        _moves.Clear();
        string? recap = _advised == 0 && _lucky + _unlucky + _dealerLucky + _dealerUnlucky == 0
            ? null
            : $"Recap: you followed the advice on {_followed} of {_advised} moves."
              + $"\n\nYou\nLucky {_lucky}\nUnlucky {_unlucky}"
              + $"\n\nDealer\nLucky {_dealerLucky}\nUnlucky {_dealerUnlucky}";
        if (recap != null && _cheated) recap += "\n\nPlayed with cheat mode on.";
        _expected = null;
        _cheated = _cheatOn;
        _advised = _followed = _lucky = _unlucky = _dealerLucky = _dealerUnlucky = 0;
        return recap;
    }

    private static string LuckLabel(string word) => word switch
    {
        LiveMode.LuckyStatus => "Lucky",
        LiveMode.UnluckyStatus => "Unlucky",
        LiveMode.DealerLuckyStatus => "Dealer lucky",
        LiveMode.DealerUnluckyStatus => "Dealer unlucky",
        _ => word,
    };

    private static string Step(Item? item) => $"item:{item}";
    private static string Steal(Item? stolen) => $"steal:{stolen}"; // nothing taken: "steal:"
    private static string Shot(Side target) => $"shot:{target}";
}
