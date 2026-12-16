using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// Counts, over one match, how often the player's next action was the advised move's first step,
/// and the lucky and unlucky breaks on both sides. <see cref="Take"/> words it and starts over.
/// </summary>
public sealed class MatchRecap
{
    private string[]? _expected; // the advised move's possible first steps, until the player acts
    private int _advised, _followed, _lucky, _unlucky, _dealerLucky, _dealerUnlucky;
    private bool _cheated; // cheat mode was on at some point in this match
    private bool _cheatOn; // cheat mode is on now, so the next match starts with it

    /// <summary>
    /// The advice now on screen. With <paramref name="eitherShot"/> ("Shoot yourself / the dealer")
    /// a shot at either side counts as following it.
    /// </summary>
    public void OnAdvice(Move move, bool eitherShot = false) => _expected = eitherShot ? [Shot(Side.Player), Shot(Side.Dealer)] : move switch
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
        if (_expected.Contains(step)) _followed++;
        _expected = null;
    }

    /// <summary>Cheat mode was switched on or off. A match played with it on for any time says so.</summary>
    public void OnCheat(bool on)
    {
        _cheatOn = on;
        _cheated |= on;
    }

    public void OnLuck(string word)
    {
        switch (word)
        {
            case LiveMode.LuckyStatus: _lucky++; break;
            case LiveMode.UnluckyStatus: _unlucky++; break;
            case LiveMode.DealerLuckyStatus: _dealerLucky++; break;
            case LiveMode.DealerUnluckyStatus: _dealerUnlucky++; break;
        }
    }

    /// <summary>The recap line, or null when nothing was counted; either way the count starts over.</summary>
    public string? Take()
    {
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

    private static string Step(Item? item) => $"item:{item}";
    private static string Steal(Item? stolen) => $"steal:{stolen}"; // nothing taken: "steal:"
    private static string Shot(Side target) => $"shot:{target}";
}
