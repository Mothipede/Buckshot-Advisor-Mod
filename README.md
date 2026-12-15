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

## Current limits

- The dealer is modelled as a worst-case opponent who knows what you know, not the game's actual
  dealer AI.
- When the gun empties (new load and new items) the position is scored from HP and items left.
- Big positions (8 shells, full item trays) only get searched 1 to 2 shots ahead in the 1.5 s budget,
  so those numbers are rougher. Small positions are solved exactly to the end of the load.
- Not modelled yet: final-round "no healing", the handcuffs cooldown, multiplayer.
