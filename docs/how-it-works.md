# How it works

[Back to the README](../README.md)


```
 ┌───────────── Buckshot Roulette (Godot 4.1) ──────────────┐
 │  override.cfg autoloads                                  │
 │   advisor_bridge.gd   watches the table each frame       │
 │   advisor_launcher.gd starts the advisor with the game   │
 └───────────────────────────┬──────────────────────────────┘
                             │ TCP 127.0.0.1:47615, one JSON message per line
                             ▼
 ┌─────────────────── BuckshotAdvisor (C#) ─────────────────┐
 │  BridgeListener ─► KnowledgeTracker ─► GameState         │
 │                                          │               │
 │  LiveMode ◄── Solver + Recommender ◄─────┘               │
 │     │ statuses, advice, recap                            │
 └─────┼────────────────────────────────────────────────────┘
       │ one JSON line per update (stdin)
       ▼
 ┌──────────── BuckshotAdvisor.Overlay (WinForms) ──────────┐
 │  OverlayForm + OverlayPainter: the CRT panel on top      │
 └──────────────────────────────────────────────────────────┘
```

1. **Bridge** (`bridge/advisor_bridge.gd`) runs inside the game. It sends the shell counts at each
   load, every shot and its result, beer ejects, your own magnifier and burner phone results,
   inverters, HP, items, cuffs and the game's phase (menu, waiver, item box...). It retries the
   connection quietly every 2 seconds, and re-sends the current load if the advisor starts late.
2. **Tracker** (`Core/Bridge/KnowledgeTracker.cs`) turns those events into a `GameState`: shells
   left, what's known about each, HP, items, whose turn.
3. **Live mode** (`Cli/LiveMode.cs`) decides what to show: a status between turns, or advice on
   your turn. It solves the position, adds the reasons and keeps the recap.
4. **Overlay** (`Overlay/`) is a separate window that draws it all and runs the animations.

## The brain

- **Expectimax search** (`Core/Solver.cs`). Every move you and the dealer can make, and every way
  the shells can come out, weighted by its chance. Small loads are solved exactly to the end of the
  load. Big ones go as deep as about a second allows (iterative deepening, with a cache of
  positions keyed by a packed 118-bit state).
- **Game rules** (`Core/Rules.cs`). Every item, the saw's double damage, cuffs, the inverter, the
  adrenaline steal (the stolen item is used at once).
- **The dealer** (`Core/DealerPolicy.cs`) plays like the game's own dealer. On an unknown shell it
  flips a coin; in double or nothing it reads the counts instead. It saws and shoots you on a known
  live, heals when hurt, looks when it doesn't know, and cuffs you when more than one shell is left.
- **When the gun runs empty** (`Core/ReloadModel.cs`). The position is scored from the HP and items
  you each carry into the next load.
- **Final round.** Once a side drops to 2 HP or less, its defibrillator wire is cut: it goes to 1 HP
  and can't heal. Cigarettes and medicine do nothing then, and the search knows it. This doesn't
  apply in double or nothing.
- **Picking between near ties** (`Core/Recommender.cs`). When moves are within a point of each
  other, it looks first if a magnifier or phone would tell you something, smokes first when you're
  hurt, and on a sure win takes the fastest kill.

