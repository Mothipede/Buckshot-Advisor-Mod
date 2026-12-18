# Building from source

[Back to the README](../README.md)


Visual Studio 2026 (or the .NET 10 SDK).

```powershell
cd BuckshotAdvisor
dotnet build BuckshotAdvisor.slnx
dotnet test Tests/BuckshotAdvisor.Tests.csproj
dotnet run -- install          # copies the build into the game's start-up, like the installer
```

Run `install` again after each build to try it in the game. Close the game first. Other commands:

| Command | Does |
|---|---|
| `dotnet run` | Rates the moves of a built-in example position |
| `dotnet run -- state.json` | Rates the moves of a position you wrote (format below) |
| `dotnet run -- live` | Live mode in the console, with the overlay (`--no-overlay` without it) |
| `dotnet run -- install --no-autostart` | Installs only the bridge, so you can start `live` by hand |
| `dotnet run -- simulate Samples/demo-game.jsonl` | Plays a recorded game into a running `live` |
| `dotnet run -- uninstall` | Takes the mod back out of the game folder (only its own lines in `override.cfg`) and deletes the advisor's data |

The in-game bridge script (`bridge/advisor_bridge.gd`) has its own check, in a headless Godot
against a fake table: see `tools/bridge-harness`.

To measure the advisor, run the bench from the `BuckshotAdvisor` folder. It's a separate tool and
isn't part of the downloads. These are the runs behind [How well it plays](how-well-it-plays.md):

```powershell
dotnet run -c Release --project Bench -- success --mode normal --matches 5000
dotnet run -c Release --project Bench -- accuracy --mode normal --positions 2000
dotnet run -c Release --project Bench -- accuracy --mode normal --hard yes --positions 100
```

| Option | Does |
|---|---|
| `--mode don` | Double or nothing instead of a normal match |
| `--player naive` | (`success` only) the comparison player: no items, shoots whoever the odds favour |
| `--cheat yes` | (`success` only) the advisor plays with cheat mode on: it sees every shell |
| `--budget ms` | Time the advisor gets per move (1500, as in the game) |
| `--reference ms` | (`accuracy` only) time the deeper search gets per position (20000) |
| `--compare ms` | (`accuracy` only) also rates this second budget on the very same positions |
| `--threads N`, `--seed N` | Cores to use, and the random seed (1) |

The success runs take a few minutes each. The hard accuracy runs take longer, because they first
have to find positions that 1.5 seconds can't solve.

Set `BuckshotAdvisor.Overlay` as the start-up project to see the overlay cycle through example
positions, or run it with `--file state.json` to watch a file.

A position file:

```json
{
  "live": 2, "blank": 2,
  "known": ["Unknown", "Unknown", "Blank", "Unknown"],
  "playerHp": 2, "dealerHp": 3, "maxHp": 4,
  "suddenDeath": false, "doubleOrNothing": false,
  "playerItems": { "MagnifyingGlass": 1, "Handsaw": 1, "Beer": 1 },
  "dealerItems": { "Cigarettes": 1, "Handcuffs": 1 },
  "turn": "Player"
}
```

`known` lists the shells, the chambered one first. Items: `MagnifyingGlass`, `Cigarettes`, `Beer`,
`Handsaw`, `Handcuffs`, `BurnerPhone`, `Inverter`, `Adrenaline`, `ExpiredMedicine`.

## Project layout

```
BuckshotAdvisor/                 open BuckshotAdvisor.slnx in Visual Studio
  Program.cs                     the command-line entry: rate a position or run a command
  Core/                          the brain, no UI
    GameState.cs                 what you can see: shells, reveals, HP, items, turn
    Rules.cs                     what every move does
    Solver.cs                    expectimax search with a time budget
    DealerPolicy.cs              how the game's dealer plays
    ReloadModel.cs               scoring a position when the gun runs empty
    Recommender.cs               from the solver's numbers to the advice and its tie-breaks
    Explainer.cs                 the "why" behind each move
    Bridge/                      bridge messages, the tracker and the localhost listener
    Overlay/                     what the overlay shows (Advice, texts), and how it's sent there
  Cli/                           live mode, the game session, the recap, setup and simulate
  Installer/                     puts the bridge in the game and takes it out exactly
  Overlay/                       the overlay window (WinForms): painter, animations, fonts
  Bench/                         measures the advisor: simulated matches and accuracy checks
  Tests/                         xUnit tests
  Samples/demo-game.jsonl        a recorded game for simulate
bridge/advisor_bridge.gd         the script that runs inside the game
packaging/                       the installer (Inno Setup) and the release build script
.github/workflows/release.yml    builds the downloads on every push
```

Every file starts with a comment saying what it does and how it fits the rest.

