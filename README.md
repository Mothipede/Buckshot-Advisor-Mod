# Buckshot-Roulette-Mod
For making optimized plays in-game.

An advisor for Buckshot Roulette: it works out the chance the next shell is live and rates every
move you can make (shoot, item use, Adrenaline steals) by your chance of winning.

## Install (for players)

No terminal, no PowerShell, no Visual Studio, no .NET to install. Windows, Steam version of the game.

1. Download **`BuckshotAdvisorSetup.exe`** from the [Releases page](https://github.com/alexmartheze/Buckshot-Roulette-Mod/releases/latest).
2. Double-click it and click **Install**. It finds Buckshot Roulette in your Steam libraries by
   itself (if it can't, it asks you to pick the game folder).
3. Start Buckshot Roulette from Steam as usual. That's it: the advisor's overlay appears in a
   corner of the screen, with no console window, and closes by itself when you quit the game. It
   shows only while the game is in front: minimize the game, press Win+D or Alt+Tab away and it
   hides with it.

**Hotkeys while playing:** Ctrl+Alt+O show/hide the overlay, Ctrl+Alt+P move it to another corner,
Ctrl+Alt+Q close the advisor until the next time you start the game.

**Uninstall:** Windows Settings > Apps > Installed apps > *Buckshot Advisor* > Uninstall. This
also puts the game folder back exactly as it was. (Verifying the game files in Steam does *not*
remove the mod, so use this.)

**Don't want an installer?** Download `BuckshotAdvisor-portable.zip` instead, unzip it anywhere and
double-click `BuckshotAdvisor.exe`. A small window installs the mod: it copies the app to
`%LocalAppData%\Programs\Buckshot Advisor` (the game starts it from there, so you can delete the
unzipped folder afterwards). Double-click it again to update or uninstall; uninstalling removes
that folder too.

**Updating:** run the newer `BuckshotAdvisorSetup.exe` (or double-click the newer portable
`BuckshotAdvisor.exe`) with the game closed. Every run brings everything up to that version: the app
in `%LocalAppData%\Programs\Buckshot Advisor` and the scripts in the game folder. It says what it
updated, or that everything was already up to date. If the game is still open, it changes nothing
and asks you to close it first.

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
  Core/StateDto.cs                the JSON format for a hand-written state
  Core/Bridge/                    live mode: bridge messages, knowledge tracker, localhost listener
  Core/Overlay/                   what the overlay shows (Advice) and how live mode feeds it (IAdviceSink)
  Installer/                      puts the bridge into the game (override.cfg) and takes it out; keeps the app folder current
  Cli/                            the live, session, simulate, setup, install and uninstall commands
  Samples/demo-game.jsonl         a recorded game for `simulate`
  Overlay/                        the overlay window on top of the game (Windows only)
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
   can act, shows the chance the next shell is live and your three best moves in the console and
   in the overlay window on top of the game. `--no-overlay` leaves the window out. The bridge
   draws nothing in the game itself: the advice shows in the overlay window.

### Set it up (once, for development)

Players use the installer above. From source, run these from the `BuckshotAdvisor` folder (or use the built exe the same way). Build the whole
solution first, so the overlay window is built too:

```
dotnet build BuckshotAdvisor.slnx
dotnet run -- install
```

`install` also adds a launcher, so the game starts the advisor in `session` mode (overlay only, ends
when the game or the overlay closes). For that it first copies the build (the advisor's `bin` folder
plus the overlay's, which a build from source keeps apart) to `%LocalAppData%\Programs\Buckshot
Advisor`, the same folder the installer uses, and points the game there; so run `install` again
after each build to try it in the game. Use `install --no-autostart` if you'd rather start `live` by
hand while developing (nothing is copied then). It finds the game through Steam's library list. If
it can't, pass the game folder:
`dotnet run -- install "D:\SteamLibrary\steamapps\common\Buckshot Roulette"`. Running it again is
harmless: it rewrites only what differs and says "already up to date" otherwise. If you already had
an `override.cfg`, it is backed up and merged, not replaced.

### Play

With autostart (the default), just start the game. To watch the console output instead, install
with `--no-autostart` and:

1. Start the advisor first: `dotnet run -- live`. It shows "Waiting for the game to start...".
2. Start Buckshot Roulette from Steam and begin a singleplayer game. The bridge retries every 2
   seconds, so the order doesn't really matter.
3. Until the first load it walks you through the intro, one step at a time: "Buckshot Roulette by
   Mike Klubnika. Loading..." during the opening logo, "Waiting for a singleplayer game..." on
   the menu, "Get yourself ready, then go through the door." (or, once double or nothing is
   unlocked, the pills), "Build up some courage, then go through the door." in the hallway, "Steady your nerves. Walking to the table...",
   "Sign the waiver." (first game only), "Looking at the rounds...", "New items. Take yours from
   the box." when the box comes out ("Out of space. The rest stays in the box." once your slots are
   full), and "The dealer checks the charges...".
4. When the shells are shown it prints the counts, then "The dealer is loading the shotgun...",
   and once the shotgun is back on the table your best first move. Then again on each of your
   turns (and after each item you use).
5. Between loads and rounds it says what is happening instead of keeping old advice: "Out of
   shells. A new load is coming...", "Round 1 won. On to round 2.", the final round's no-healing
   rule, being shot down and brought back, "You beat the dealer. Nice.", double or nothing, the
   cash and the way back to the menu.

When moves are within one point of each other and you hold a magnifying glass or burner phone that
would tell you something, the advice is to look first ("Use Magnifying Glass, then decide"). Looking
costs nothing and is worth no more later.

When one of your shots goes the unlikely way (a 3 in 10 chance or less), the overlay flashes
"Lucky." or "Unlucky." for two seconds, then shows what came next.

To stop, press Ctrl+Alt+Q (or Ctrl+C in the advisor's window). Back at the main menu it shows
"Waiting for a singleplayer game..." again and picks up the next game.

If the advisor starts after a load has begun, the bridge re-sends everything since that load, so it
catches up. If the shells ever stop adding up (it prints why), advice is back at the next load.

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
wasn't one), and deletes the app folder `install` copied (the installer's own is left to Windows'
uninstall). If the game ever misbehaves, this is the first thing to do; verifying the game files in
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
chance of winning, the chance the next shell is live and what you know about each shell. It never
takes focus from the game, and it hides whenever the game isn't the window in front (until the
game window exists it stays up, saying it's waiting). It only redraws when the advice changes,
plus light animation (see Look below) that stops when it's minimized or hidden.

- **Buttons:** **i** explains why each move gets its win chance (what can happen, how likely, and
  your chance after each) and what the percentages mean; **v** expands the panel to show the
  charges, shell counts and what your win chance would be with the other moves ("If you do this
  instead"); **_** shrinks it to a small tab, click the tab to bring it back. Clicking them doesn't take focus from the game; the rest of the panel just sits there.
- **Shells:** red = live, blue = blank, "?" = unknown. A shell counts as known when you saw it
  (magnifier, phone) or when the counts settle it (e.g. 0 live left means every shell is blue).
- **Hotkeys:** Ctrl+Alt+O show/hide, Ctrl+Alt+P move to the next corner, Ctrl+Alt+Q quit the
  advisor until the next time you start the game (with `live`, start it again).
- **Try it without the game:** set `BuckshotAdvisor.Overlay` as the startup project and run it; it
  cycles through example positions. `--file state.json` shows a state file and updates every time
  you save it.
- **With live mode:** the advisor starts the overlay itself (`OverlayProcessSink`) and sends it one
  JSON line per update on its standard input. Closing the advisor closes the overlay. If the
  overlay window goes away any other way (it crashed or was killed), the next update reopens it.
- **Look:** styled after the game's mood, like a defibrillator screen in a gun-metal box: green
  phosphor text with scanlines, your and the dealer's charges as lightning bolts, shells drawn as
  shotgun shells (red live, blue blank, dark "?" unknown, arrow under the chambered one). It's all
  drawn in code with the free VT323 font (SIL Open Font License, `Overlay/Fonts/`); no game assets.
  Small touches: the box glides to its new size and the text prints in; the charges breathe,
  flare when you expand, and a last charge flickers like a failing bulb; the green text wavers and
  a faint scan bar rolls down like an old CRT; "Waiting..." dots hop in turn; the corner screws are
  turned every which way. That runs at about 14 frames a second and stops when minimized or hidden.
  Add `--theme plain` for the original flat panel.

## Current limits

- The dealer is modelled as a worst-case opponent who knows what you know, not the game's actual
  dealer AI.
- When the gun empties (new load and new items) the position is scored from HP and items left.
- Big positions (8 shells, full item trays) only get searched 1 to 2 shots ahead in the 1.5 s budget,
  so those numbers are rougher. Small positions are solved exactly to the end of the load.
- Not modelled yet: final-round "no healing", the handcuffs cooldown, multiplayer.
