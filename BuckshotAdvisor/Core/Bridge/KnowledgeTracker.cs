namespace BuckshotAdvisor.Core.Bridge;

/// <summary>
/// Turns the stream of public bridge messages into a <see cref="GameState"/> the solver can use.
///
/// Who owns what:
/// - Shell knowledge (counts, Known, CurrentInverted) comes only from events: load, shot, eject,
///   reveal and invert. These follow the same conventions as <see cref="Rules"/>.
/// - HP, items, handcuffs and the handsaw come from snapshots (load and state), because the game
///   tells us those directly and a snapshot can't drift.
///
/// If the messages ever contradict each other (say a shell we knew was live fires blank), the
/// tracker marks itself out of sync and waits for the next load instead of giving wrong advice.
///
/// Cheat mode: a tracker made with cheat = true also takes <see cref="ShellsMessage"/> (the real
/// shell order) and lays it over Known after every message, so every shell is known; and it notes
/// when the dealer looks at the chambered shell (<see cref="GameState.DealerKnowsCurrent"/>), so the
/// solver still predicts the dealer from what HE knows. A fair tracker (the default) ignores shell
/// orders and behaves exactly as it always has. Live mode keeps one of each, so switching cheat
/// mode off goes straight back to the player's own knowledge.
/// </summary>
public sealed class KnowledgeTracker(bool cheat = false, bool oldBrain = false)
{
    /// <summary>True for the cheat-mode tracker, which uses the real shell order.</summary>
    public bool Cheat { get; } = cheat;

    /// <summary>A new tracker of the same kind, which has seen nothing yet.</summary>
    public KnowledgeTracker Fresh() => new(Cheat, oldBrain);

    /// <summary>The last real shell order the bridge sent for this load (cheat mode), or null.</summary>
    private Shell[]? _truth;

    /// <summary>What the player knows right now. Only meaningful while <see cref="IsReady"/>.</summary>
    public GameState State { get; private set; } = new();

    /// <summary>True once a load has been seen and nothing has contradicted it since.</summary>
    public bool IsReady => HasLoad && OutOfSyncReason == null;

    /// <summary>False until the first load: joining halfway through a load means counts are unknown.</summary>
    public bool HasLoad { get; private set; }

    /// <summary>Why the tracker stopped trusting its state, or null when all is well.</summary>
    public string? OutOfSyncReason { get; private set; }

    // Feeds one bridge message into the tracker.
    public void Apply(BridgeMessage message)
    {
        ApplyEvent(message);
        if (Cheat) LayTruth();
    }

    private void ApplyEvent(BridgeMessage message)
    {
        // Send each kind of message to the method that handles it.
        switch (message)
        {
            case LoadMessage m: Load(m); break;
            case StateMessage m: Snapshot(m); break;
            case TurnMessage m: State.Turn = m.Side; break;
            case ItemMessage m: UseItem(m); break;
            // Shell events only make sense relative to a load we saw.
            case ShotMessage m when HasLoad: Shot(m); break;
            case EjectMessage m when HasLoad: Eject(m); break;
            case RevealMessage m when HasLoad: Reveal(m); break;
            case InvertMessage when HasLoad: Invert(); break;
            case ShellsMessage m when Cheat: _truth = [.. m.Order]; break;
        }
    }

    /// <summary>
    /// Cheat mode: makes Known the real shell order, when the last order the bridge sent fits the
    /// shells we count. It may not fit for a moment: the game takes a fired shell out of its list a
    /// little before the bridge reports the shot. Then the shells behind it are still right, and
    /// the next message lays the order again. Run after every message, so an inverter or a shot
    /// that comes in after the new order can't leave a stale shell behind.
    /// </summary>
    private void LayTruth()
    {
        // Only lay the order when it matches the number of shells we count.
        if (_truth == null || !HasLoad || _truth.Length != State.Remaining) return;
        var known = new ShellKnowledge[_truth.Length];
        int live = 0;
        // Copy the real order into Known and recount lives and blanks from it.
        for (int i = 0; i < _truth.Length; i++)
        {
            known[i] = ToKnowledge(_truth[i]);
            if (_truth[i] == Shell.Live) live++;
        }
        State.Known = known;
        State.Live = live;
        State.Blank = _truth.Length - live;
        State.CurrentInverted = false; // the order already shows the shell after the inverter
    }

    // A new load: start a fresh state from the load's snapshot.
    private void Load(LoadMessage m)
    {
        State = new GameState
        {
            Live = m.Live,
            Blank = m.Blank,
            Known = new ShellKnowledge[m.Live + m.Blank],
            PlayerHp = m.PlayerHp,
            DealerHp = m.DealerHp,
            MaxHp = m.MaxHp,
            PlayerItems = StateDto.ToCounts(m.PlayerItems),
            DealerItems = StateDto.ToCounts(m.DealerItems),
            Turn = Side.Player, // the player always acts first after the dealer loads
            DoubleOrNothing = State.DoubleOrNothing, // the mode lasts the whole match
            SuddenDeath = State.SuddenDeath,
            ItemsCarryOver = State.ItemsCarryOver,
            ItemsPerBox = m.ItemsPerBox ?? 0, // an older bridge doesn't say: no restock counted
            LoadIndex = m.LoadIndex ?? 0,
            DealerSawCigs = State.DealerSawCigs && !OnClearedTable(m),
        };
        if (!oldBrain) State.LayTrays(m.PlayerTray, m.DealerTray);
        // A clean slate: any earlier desync is forgotten.
        HasLoad = true;
        OutOfSyncReason = null;
        _truth = null; // the bridge sends this load's order right after the load
    }

    /// <summary>
    /// The first load of a round on a table the game has cleared, which also empties the dealer's list of items he
    /// has seen. After doubling nothing is cleared: then a tray holds more than the one box just dealt.
    /// </summary>
    private static bool OnClearedTable(LoadMessage m) =>
        m.LoadIndex == 0 && m.ItemsPerBox is { } box
        && m.PlayerItems.Values.Sum() <= box && m.DealerItems.Values.Sum() <= box;

    // Copy the public table state (health, items, cuffs, saw, mode).
    private void Snapshot(StateMessage m)
    {
        State.PlayerHp = m.PlayerHp;
        State.DealerHp = m.DealerHp;
        State.MaxHp = m.MaxHp;
        State.PlayerItems = StateDto.ToCounts(m.PlayerItems);
        State.DealerItems = StateDto.ToCounts(m.DealerItems);
        State.PlayerCuffed = m.PlayerCuffed;
        State.DealerCuffed = m.DealerCuffed;
        // Cuffs still on after the skipped turn: whoever moves can't cuff again until they come off.
        State.CuffsOn = (m.DealerCuffsOn && !m.DealerCuffed) || (m.PlayerCuffsOn && !m.PlayerCuffed);
        State.SawActive = m.SawActive;
        State.DoubleOrNothing = m.DoubleOrNothing;
        State.SuddenDeath = m.SuddenDeath;
        State.ItemsCarryOver = m.ItemsCarryOver;
        if (!oldBrain) State.LayTrays(m.PlayerTray, m.DealerTray);
    }

    private void UseItem(ItemMessage m)
    {
        // Inventories come from the next snapshot; only effects that matter before it are applied.
        // An adrenaline steal acts as the stolen item.
        Item used = m.Used;
        if (used == Item.Handsaw) State.SawActive = true;
        if (used == Item.Handcuffs) State.SetCuffed(Rules.Other(m.By), true);
        // The player stole his cigarettes: he no longer counts that pack. (The trays are still the ones before the steal.)
        if (used == Item.Cigarettes && m.By == Side.Player && m.Item == Item.Adrenaline && State.DealerSawCigs)
            State.DealerSawCigs = Rules.StillSeesCigs(State);
        // Cheat mode: the dealer now knows the chambered shell, until it leaves the gun. (In fair
        // play the player doesn't know it either, so the fair tracker has no use for this.)
        if (Cheat && used == Item.MagnifyingGlass && m.By == Side.Dealer) State.DealerKnowsCurrent = true;
        // Double or nothing: his call named one of the later shells, and he remembers it.
        if (used == Item.BurnerPhone && m.By == Side.Dealer && State.DoubleOrNothing && State.Remaining > 1)
        {
            State.DealerEarlierCall = State.DealerCall;
            State.DealerCall = State.Remaining - 1;
        }
    }

    private void Shot(ShotMessage m)
    {
        // The cigarettes he last counted, which can put him off medicine on his next turn.
        if (m.Shooter == Side.Dealer)
            State.DealerSawCigs = State.DealerItems[(int)Item.Cigarettes] > 0
                                  || (State.DealerItems[(int)Item.Adrenaline] > 0 && State.PlayerItems[(int)Item.Cigarettes] > 0);
        // The fired shell leaves the gun; the saw is used up either way.
        RemoveChambered(m.Result, "shot");
        State.SawActive = false;

        // Same turn rule as Rules.Shoot: a blank on yourself keeps the turn.
        bool keepTurn = m.Result == Shell.Blank && m.Shooter == m.Target;
        State.Turn = m.Shooter;
        // Otherwise the turn passes, unless the other side is cuffed.
        if (!keepTurn) Rules.PassTurn(State);
    }

    private void Eject(EjectMessage m)
    {
        // The bridge couldn't see the ejected shell: we've lost count.
        if (m.Result is not { } shell)
        {
            Desync("a shell was ejected but its colour wasn't seen");
            return;
        }
        RemoveChambered(shell, "ejected shell");
    }

    /// <summary>Takes the chambered shell out, given what it turned out to be when it left.</summary>
    private void RemoveChambered(Shell seen, string what)
    {
        // Nothing should be left to remove.
        if (State.Remaining == 0) { Desync($"{what} but the gun should be empty"); return; }

        // What we thought it was must match what it turned out to be.
        var known = State.Known[0];
        if (known != ShellKnowledge.Unknown && known != ToKnowledge(seen))
            Desync($"{what} was {seen} but was already known to be {known}");

        // Live/Blank count a still-unknown inverted shell by its original type (see GameState).
        bool countedAsLive = known == ShellKnowledge.Unknown && State.CurrentInverted
            ? seen == Shell.Blank
            : seen == Shell.Live;

        // Take it off the counts and drop it from the front of Known.
        if (countedAsLive) State.Live--; else State.Blank--;
        State.Known = State.Known[1..];
        State.CurrentInverted = false;
        State.DealerKnowsCurrent = false; // whatever the dealer saw has left the gun

        CheckKnownFitsCounts();
    }

    private void Reveal(RevealMessage m)
    {
        // The position has to be a shell that's still in the gun.
        if (m.Position < 0 || m.Position >= State.Remaining)
        {
            Desync($"reveal at position {m.Position + 1} but only {State.Remaining} shells are left");
            return;
        }

        var seen = ToKnowledge(m.Shell);
        var known = State.Known[m.Position];
        // Already known: just check it agrees.
        if (known != ShellKnowledge.Unknown)
        {
            if (known != seen) Desync($"shell {m.Position + 1} showed {m.Shell} but was already known to be {known}");
            return;
        }

        if (m.Position == 0 && State.CurrentInverted)
        {
            // We now see the real (post-inverter) type, so recount it as that type (as Rules does).
            State.Recount(m.Shell == Shell.Live);
            State.CurrentInverted = false;
        }
        // Record what the player saw.
        State.Known[m.Position] = seen;
        CheckKnownFitsCounts();
    }

    private void Invert()
    {
        // Nothing to flip.
        if (State.Remaining == 0) { Desync("inverter used on an empty gun"); return; }

        // Known shells just swap type; an unknown one is marked as flipped.
        State.FlipCurrent();
    }

    private void CheckKnownFitsCounts()
    {
        // Sanity checks after a shell leaves or is revealed.
        if (State.Live < 0 || State.Blank < 0)
            Desync("more shells of one type left the gun than were loaded");
        else if (State.KnownLiveCount() > State.Live || State.KnownBlankCount() > State.Blank)
            Desync("the revealed shells don't fit the shell counts");
    }

    // Keeps the first reason; later ones are usually knock-on effects.
    private void Desync(string reason) => OutOfSyncReason ??= reason;

    // Bridge Shell -> solver ShellKnowledge.
    private static ShellKnowledge ToKnowledge(Shell s) => s == Shell.Live ? ShellKnowledge.Live : ShellKnowledge.Blank;
}
