# Buckshot-Roulette-Mod
For making optimized plays in-game.

An advisor for Buckshot Roulette: it works out the chance the next shell is live and rates every
move you can make (shoot, item use, Adrenaline steals) by your chance of winning.

## Install (for players)

No terminal, no PowerShell, no Visual Studio, no .NET to install. Windows, Steam version of the game.

1. Download **`BuckshotAdvisorSetup.exe`** from the [Releases page](https://github.com/alexmartheze/Buckshot-Roulette-Mod/releases/latest).
2. Double-click it and click **Install**. It finds Buckshot Roulette in your Steam libraries by
   itself (if it can't, it asks you to pick the game folder).
3. Start Buckshot Roulette from Steam as usual. The advisor's overlay appears in a corner of the
   screen and closes by itself when you quit the game.

**Hotkeys while playing:** Ctrl+Alt+O show/hide the overlay, Ctrl+Alt+P move it to another corner,
Ctrl+Alt+Q close the advisor until the next time you start the game.

**Uninstall:** Windows Settings > Apps > Installed apps > *Buckshot Advisor* > Uninstall. This
also puts the game folder back exactly as it was. (Verifying the game files in Steam does *not*
remove the mod, so use this.)

**Don't want an installer?** Download `BuckshotAdvisor-portable.zip` instead, unzip it anywhere and
double-click `BuckshotAdvisor.exe`. A small window installs the mod; double-click it again later to
update or uninstall. Keep the folder where it is: the game starts the advisor from there.

Windows may show "Windows protected your PC" the first time, because the download isn't signed by a
company. Click *More info* > *Run anyway*.

### What the install changes

Nothing of the game's own files. It adds three files next to `Buckshot Roulette.exe`:
`override.cfg` (a settings file Godot games read at start-up; an existing one is backed up and
merged), `advisor_bridge.gd` (reads what's on the table) and `advisor_launcher.gd` (starts the
advisor with the game). The app itself goes to `%LocalAppData%\Programs\Buckshot Advisor`. It
doesn't need, and doesn't conflict with, the community mod loaders that patch the game's exe.

## Layout

```
BuckshotAdvisor/                  <- open BuckshotAdvisor.slnx in Visual Studio 2026
  BuckshotAdvisor.slnx            solution (same folder as the project)
  BuckshotAdvisor.csproj          console app (.NET 10)
  Program.cs                      reads a game state (JSON) and prints the ranked moves
  Core/GameState.cs               what the player can see: shells, reveals, HP, items, turn
  Core/Rules.cs                   game rules: shots, every item, handcuffs, inverter...
  Core/Solver.cs                  expectimax search with a time budget
  Core/StateJson.cs               the JSON format for a hand-written state
  Core/Bridge/                    live mode: bridge messages, knowledge tracker, localhost listener
  Core/Overlay/                   what the overlay shows (Advice) and how live mode feeds it (IAdviceSink)
  Installer/                      puts the bridge into the game (override.cfg) and takes it out
  Cli/                            the live, session, simulate, setup, install and uninstall commands
  Samples/demo-game.jsonl         a recorded game for `simulate`
  Overlay/                        the in-game overlay window (Windows only)
  Tests/                          xUnit tests (Test Explorer in VS)
bridge/advisor_bridge.gd          the script that runs inside the game (Godot 4.1)
packaging/                        the Windows installer (Inno Setup) and the release build script
.github/workflows/release.yml     builds the installer on every push; attaches it to v* tag releases
```

## How it connects to the game

1. **Bridge (in the game):** a small GDScript file the game loads at start-up. It sends what you
   can see over `127.0.0.1` as JSON. `BuckshotAdvisor install` puts it in; you never open Godot.
2. **Advisor (this C# solution):** receives the JSON, runs the solver, and shows the best move in
   the console and in the overlay window. See "Live mode" below.

The bridge only sends public info: shell counts when loaded, shots fired, beer ejects, and your own
magnifier / burner phone reveals. It never reads the hidden shell order, so it's a card-counter, not
a wallhack.

## Trying it now

Run the project (F5) for a built-in example, or pass a state file. (Double-clicking the built exe in
Explorer runs the player setup instead, since nobody can type a command there.)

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

## Live mode: advice while you play

Live mode connects the advisor to a running game. Three pieces work together:

1. **The bridge** (`bridge/advisor_bridge.gd`) runs inside the game. Godot games read an optional
   `override.cfg` next to the exe at start-up; the installer adds one line there that tells the game
   to load our script as an extra node. The game's own files are never changed. The bridge watches
   the table and sends what you can see to `127.0.0.1:47615` (your PC only, never the network).
2. **The tracker** (`Core/Bridge/KnowledgeTracker.cs`) turns those events into a game state: shell
   counts at load, every shell that leaves the gun, your own magnifier and burner phone results,
   inverters, HP, items and handcuffs.
3. **Live mode** (`BuckshotAdvisor live`) listens, keeps the tracker up to date and, every time you
   can act, shows the chance the next shell is live and your three best moves: in the console and
   in the overlay window on top of the game (`--no-overlay` for the console only).

### Set it up (once, for development)

Players use the installer above. From source, run these from the `BuckshotAdvisor` folder (or use the built exe the same way). Build the whole
solution first, so the overlay window is built too:

```
dotnet build BuckshotAdvisor.slnx
dotnet run -- install
```

`install` also adds a launcher, so the game starts this exe in `session` mode (overlay only, ends
when the game or the overlay closes). Use `install --no-autostart` if you'd rather start `live` by
hand while developing. It finds the game through Steam's library list. If it can't, pass the game folder:
`dotnet run -- install "D:\SteamLibrary\steamapps\common\Buckshot Roulette"`. Running it again is
harmless (it updates the script). If you already had an `override.cfg`, it is backed up and merged,
not replaced.

### Play

With autostart (the default), just start the game. To watch the console output instead, install
with `--no-autostart` and:

1. Start the advisor first: `dotnet run -- live`. It says it's waiting for the game.
2. Start Buckshot Roulette from Steam and begin a singleplayer game. The advisor prints
   "Game connected". The bridge retries every 2 seconds, so the order doesn't really matter.
3. When the dealer loads the shotgun the advisor prints the counts, and on each of your turns (and
   after each item you use) it prints the best moves.

If the advisor starts after a load has begun, the bridge re-sends everything since that load, so it
catches up. If it ever loses track (it prints why), advice resumes at the next load.

### Try it without the game

```
dotnet run -- live
dotnet run -- simulate Samples/demo-game.jsonl      (in a second terminal)
```

`simulate` plays a recorded game into live mode. A script is one bridge message (JSON) per line,
plus `wait 1500` pauses and `#` comments.

### Remove it

```
dotnet run -- uninstall
```

This deletes the script and puts `override.cfg` back exactly as it was (or removes it if there
wasn't one). If the game ever misbehaves, this is the first thing to do; verifying the game files in
Steam does not remove `override.cfg`.

### Making a release

Push a tag like `v1.0.0`. The `Build release` workflow tests the code, builds
`BuckshotAdvisorSetup.exe` and `BuckshotAdvisor-portable.zip` (self-contained, win-x64) and attaches
both to a GitHub Release. Every other push builds them too: download them from the workflow run's
*Artifacts* to test before tagging. To build them on your own PC: `pwsh packaging/build-release.ps1`
(the installer needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)). The same files can be
uploaded to Nexus Mods or itch.io; there is no Thunderstore community for Buckshot Roulette.

### What the bridge never sends

The hidden shell order, and anything the dealer learns from his own magnifier or phone. A shot's
result is read from the health counter, a beer's from the ejected shell's colour, and your burner
phone result from the text on screen. Multiplayer isn't supported: there the bridge stays quiet.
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
