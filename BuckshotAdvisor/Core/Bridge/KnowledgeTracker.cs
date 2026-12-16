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
/// </summary>
public sealed class KnowledgeTracker
{
    /// <summary>What the player knows right now. Only meaningful while <see cref="IsReady"/>.</summary>
    public GameState State { get; private set; } = new();

    /// <summary>True once a load has been seen and nothing has contradicted it since.</summary>
    public bool IsReady => HasLoad && OutOfSyncReason == null;

    /// <summary>False until the first load: joining halfway through a load means counts are unknown.</summary>
    public bool HasLoad { get; private set; }

    /// <summary>Why the tracker stopped trusting its state, or null when all is well.</summary>
    public string? OutOfSyncReason { get; private set; }

    public void Apply(BridgeMessage message)
    {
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
        }
    }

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
            PlayerItems = ToCounts(m.PlayerItems),
            DealerItems = ToCounts(m.DealerItems),
            Turn = Side.Player, // the player always acts first after the dealer loads
            DoubleOrNothing = State.DoubleOrNothing, // the mode lasts the whole match
            SuddenDeath = State.SuddenDeath,
        };
        HasLoad = true;
        OutOfSyncReason = null;
    }

    private void Snapshot(StateMessage m)
    {
        State.PlayerHp = m.PlayerHp;
        State.DealerHp = m.DealerHp;
        State.MaxHp = m.MaxHp;
        State.PlayerItems = ToCounts(m.PlayerItems);
        State.DealerItems = ToCounts(m.DealerItems);
        State.PlayerCuffed = m.PlayerCuffed;
        State.DealerCuffed = m.DealerCuffed;
        // Cuffs still on after the skipped turn: whoever moves can't cuff again until they come off.
        State.CuffsOn = (m.DealerCuffsOn && !m.DealerCuffed) || (m.PlayerCuffsOn && !m.PlayerCuffed);
        State.SawActive = m.SawActive;
        State.DoubleOrNothing = m.DoubleOrNothing;
        State.SuddenDeath = m.SuddenDeath;
    }

    private void UseItem(ItemMessage m)
    {
        // Inventories come from the next snapshot; only effects that matter before it are applied.
        Item used = m.Item == Item.Adrenaline && m.Stolen is { } stolen ? stolen : m.Item;
        if (used == Item.Handsaw) State.SawActive = true;
        if (used == Item.Handcuffs) State.SetCuffed(Rules.Other(m.By), true);
    }

    private void Shot(ShotMessage m)
    {
        RemoveChambered(m.Result, "shot");
        State.SawActive = false;

        // Same turn rule as Rules.Shoot: a blank on yourself keeps the turn.
        bool keepTurn = m.Result == Shell.Blank && m.Shooter == m.Target;
        if (keepTurn) { State.Turn = m.Shooter; return; }
        var next = Rules.Other(m.Shooter);
        if (State.IsCuffed(next)) { State.SetCuffed(next, false); State.CuffsOn = true; State.Turn = m.Shooter; }
        else { State.Turn = next; State.CuffsOn = false; }
    }

    private void Eject(EjectMessage m)
    {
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
        if (State.Remaining == 0) { Desync($"{what} but the gun should be empty"); return; }

        var known = State.Known[0];
        if (known != ShellKnowledge.Unknown && known != ToKnowledge(seen))
            Desync($"{what} was {seen} but was already known to be {known}");

        // Live/Blank count a still-unknown inverted shell by its original type (see GameState).
        bool countedAsLive = known == ShellKnowledge.Unknown && State.CurrentInverted
            ? seen == Shell.Blank
            : seen == Shell.Live;

        if (countedAsLive) State.Live--; else State.Blank--;
        State.Known = State.Known[1..];
        State.CurrentInverted = false;

        CheckKnownFitsCounts();
    }

    private void Reveal(RevealMessage m)
    {
        if (m.Position < 0 || m.Position >= State.Remaining)
        {
            Desync($"reveal at position {m.Position + 1} but only {State.Remaining} shells are left");
            return;
        }

        var seen = ToKnowledge(m.Shell);
        var known = State.Known[m.Position];
        if (known != ShellKnowledge.Unknown)
        {
            if (known != seen) Desync($"shell {m.Position + 1} showed {m.Shell} but was already known to be {known}");
            return;
        }

        if (m.Position == 0 && State.CurrentInverted)
        {
            // We now see the real (post-inverter) type, so recount it as that type (as Rules does).
            if (m.Shell == Shell.Live) { State.Blank--; State.Live++; }
            else { State.Live--; State.Blank++; }
            State.CurrentInverted = false;
        }
        State.Known[m.Position] = seen;
        CheckKnownFitsCounts();
    }

    private void Invert()
    {
        if (State.Remaining == 0) { Desync("inverter used on an empty gun"); return; }

        switch (State.Known[0])
        {
            case ShellKnowledge.Live:
                State.Known[0] = ShellKnowledge.Blank; State.Live--; State.Blank++; break;
            case ShellKnowledge.Blank:
                State.Known[0] = ShellKnowledge.Live; State.Blank--; State.Live++; break;
            default:
                State.CurrentInverted = !State.CurrentInverted; break;
        }
    }

    private void CheckKnownFitsCounts()
    {
        if (State.Live < 0 || State.Blank < 0)
            Desync("more shells of one type left the gun than were loaded");
        else if (State.KnownLiveCount() > State.Live || State.KnownBlankCount() > State.Blank)
            Desync("the revealed shells don't fit the shell counts");
    }

    private void Desync(string reason) => OutOfSyncReason ??= reason;

    private static ShellKnowledge ToKnowledge(Shell s) => s == Shell.Live ? ShellKnowledge.Live : ShellKnowledge.Blank;

    private static int[] ToCounts(Dictionary<Item, int>? items)
    {
        var counts = new int[GameState.ItemKinds];
        if (items != null)
            foreach (var (item, n) in items) counts[(int)item] = n;
        return counts;
    }
}
