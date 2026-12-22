namespace BuckshotAdvisor.Core;

/// <summary>
/// Drops moves that can never do better than another move the solver still offers, so the search visits
/// fewer positions. It only removes a move when some kept move is at least as good for the mover in every
/// line of play, so the answers stay the same. The one place where the score at the end of a load can
/// disagree is round 3 (<see cref="ReloadNormal"/>) with more than 4 items on the player's tray: it may then
/// rate a tray higher with an item less, because the next box fits. Using items up for that alone lost in
/// played-out rounds, except for the packs below, so those moves stay out as well.
///
/// Two facts the rules lean on:
/// <list type="bullet">
/// <item>After the last shell the load ends and the position is scored by <see cref="Solver.Heuristic"/>,
/// which only sees health, item counts and a saw left on the gun: a spent item is pure loss there, and nobody
/// moves again. The one exception is a cigarette pack that only takes up room
/// (<see cref="ReloadNormal.PacksInTheWay"/>).</item>
/// <item>While the opponent has no Adrenaline left (opponents never gain items within a load), an extra item
/// or an extra point of health never hurts the mover: the opponent's options don't depend on them, and the
/// mover can always just ignore the item. With Adrenaline the opponent could steal it, so these rules don't
/// apply then.</item>
/// </list>
/// </summary>
public static class MoveFilter
{
    /// <summary>True when <paramref name="m"/> (a move by the side to play) is never better than a move that is kept.</summary>
    public static bool IsDominated(GameState s, Move m)
    {
        if (m.Kind == MoveKind.UseItem)
        {
            // Racking the last shell just spends the beer: shooting it is at least as good
            // (the last shell's type is always settled by the counts, see the one-shell case below).
            // Except a blank under a sawn-off barrel: the shot wastes the saw, the beer keeps it for the next load.
            return m.Item == Item.Beer && s.Remaining == 1 && !(s.RealDealer && s.SawActive && s.ChanceCurrentLive() == 0);
        }

        // Chance the chambered shell is live, and who is who.
        double pLive = s.ChanceCurrentLive();
        var them = Rules.Other(s.Turn);
        bool atSelf = m.Kind == MoveKind.ShootSelf;

        // One shell left means its type is known from the counts (pLive is 0 or 1), the gun is empty after
        // this shot, and nobody moves again. Shoot a live at the opponent, a blank at yourself, and spend
        // nothing extra, except a cigarette that would only fill a place the next box needs.
        bool makesRoom = m.WithSmoke && s.Remaining == 1 && s.Turn == Side.Player && ReloadNormal.PacksInTheWay(s) > 0;
        if (s.Remaining == 1 && (m.WithCuffs || (m.WithSmoke && !makesRoom) || (m.WithSaw && pLive == 0) || (atSelf ? pLive == 1 : pLive == 0)))
            return true;

        // A blank at yourself keeps your turn, so cuffs (or a spare cigarette) now do nothing that the
        // same on your next shot can't do.
        if ((m.WithCuffs || m.WithSmoke) && !makesRoom && atSelf && pLive == 0) return true;

        // A sure live at the opponent:
        if (pLive == 1 && !atSelf)
        {
            // Damage this shot does (2 with a saw).
            int dmg = s.SawActive || m.WithSaw ? 2 : 1;
            // A sure kill: nothing used alongside it matters.
            if (s.HpOf(them) <= 1 && m.WithSaw) return true;
            if (s.HpOf(them) <= dmg && m.WithCuffs) return true;
        }

        // A saw only helps a live shot at the opponent that wouldn't kill anyway. On a sure blank, or an
        // opponent on 1 HP, it's just a spent item, which is safe to call worse only while the opponent can't
        // steal it. (The solver only offers a saw on a shot at yourself while he can, to deny it.)
        return m.WithSaw && s.ItemsOf(them)[(int)Item.Adrenaline] == 0 && (pLive == 0 || s.HpOf(them) <= 1);
    }
}
