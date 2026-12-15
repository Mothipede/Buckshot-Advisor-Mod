# Buckshot-Roulette-Mod
For making optimized plays in-game.

An advisor for Buckshot Roulette: it works out the chance the next shell is live and rates every
move you can make (shoot, item use, Adrenaline steals) by your chance of winning.

## Layout

```
BuckshotAdvisor/                  <- open BuckshotAdvisor.slnx in Visual Studio 2026
  BuckshotAdvisor.slnx            solution (same folder as the project)
  BuckshotAdvisor.csproj          console app (.NET 10)
  Program.cs                      reads a game state (JSON) and prints the ranked moves
  Core/GameState.cs               what the player can see: shells, reveals, HP, items, turn
  Core/Rules.cs                   game rules: shots, every item, handcuffs, inverter...
  Core/Solver.cs                  expectimax search with a time budget
  Core/StateJson.cs               the JSON format (also what the in-game bridge will send)
  Core/Overlay/                   what the overlay shows (Advice) and how live mode feeds it (IAdviceSink)
  Overlay/                        the in-game overlay window (Windows only)
  Tests/                          xUnit tests (Test Explorer in VS)
```

## How it will connect to the game

1. **Bridge (in the game, not written yet):** a tiny GDScript file the game loads at start-up. It
   sends what you can see over `127.0.0.1` as JSON. The C# app will install it with one click; you
   never open Godot.
2. **Advisor (this C# solution):** receives the JSON, runs the solver, shows the best move.

The bridge only sends public info: shell counts when loaded, shots fired, beer ejects, and your own
magnifier / burner phone reveals. It never reads the hidden shell order, so it's a card-counter, not
a wallhack.

## Trying it now

Run the project (F5) for a built-in example, or pass a state file:

```json
{
  "live": 2, "blank": 2,
  "known": ["Unknown", "Unknown", "Blank", "Unknown"],
  "playerHp": 2, "dealerHp": 3, "maxHp": 4,
  "playerItems": { "MagnifyingGlass": 1, "Handsaw": 1, "Beer": 1 },
  "dealerItems": { "Cigarettes": 1, "Handcuffs": 1 },
  "turn": "Player"
}
```

`known` is per shell, chambered shell first (`Unknown`, `Live`, `Blank`). Item names:
MagnifyingGlass, Cigarettes, Beer, Handsaw, Handcuffs, BurnerPhone, Inverter, Adrenaline,
ExpiredMedicine.

## The overlay

A small see-through panel in a corner of the screen, on top of the game: the move to make, your
chance of winning, the chance the next shell is live and what you know about each shell. It can't
be clicked (clicks go to the game) and never takes focus. It only redraws when the advice changes,
so it costs nothing while you think.

- **Hotkeys:** Ctrl+Alt+O show/hide, Ctrl+Alt+P move to the next corner, Ctrl+Alt+Q close.
- **Try it without the game:** set `BuckshotAdvisor.Overlay` as the startup project and run it; it
  cycles through example positions. `--file state.json` shows a state file and updates every time
  you save it.
- **With live mode:** the advisor starts the overlay itself (`OverlayProcessSink`) and sends it one
  JSON line per update on its standard input. Closing the advisor closes the overlay.

## Current limits

- The dealer is modelled as a worst-case opponent who knows what you know, not the game's actual
  dealer AI.
- When the gun empties (new load and new items) the position is scored from HP and items left.
- Big positions (8 shells, full item trays) only get searched 1 to 2 shots ahead in the 1.5 s budget,
  so those numbers are rougher. Small positions are solved exactly to the end of the load.
- Not modelled yet: final-round "no healing", the handcuffs cooldown, multiplayer.
