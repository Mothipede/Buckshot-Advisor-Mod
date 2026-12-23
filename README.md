# Buckshot Advisor Mod

**A 'card-counting' coach for Buckshot Roulette.** It reads what's on the table, works out every
line of play to the end of the load, and tells you the move most likely to win, with the reasons.

*By Møth.* Single player, Steam version, Windows.

<p align="center">
  <img src="docs/images/hero-new-advice.gif" width="420" alt="The overlay: Hold on..., then the advice switches on: Use Handsaw, then shoot the dealer, 73% chance to win">
</p>

## What it does

| | |
|---|---|
| **Advice** | Your best move each turn (shoot, item, adrenaline steal, saw or cuffs) and your chance of winning with it. |
| **Odds** | The chance the next shell is live, and what's known about each shell. Hover a value for the exact number. |
| **Why** | **i** explains each move: what can happen, how likely, and your chance after each outcome. **v** shows the alternatives. |
| **Companion** | Walks you through the match between turns: the item box, the dealer's turn, the cut wire, double or nothing. |
| **Achievements** | Points out Steam achievements you can earn right now, and skips the ones Steam says you have. For example, it tells you when you're 2 item types or fewer away from **Full House** (all 9 kinds of item in one turn). |
| **Luck** | Flags shots that went the unlikely way (3 in 10 or less), for you and the dealer. |
| **Recap** | After a win: how often you followed the advice, your luck, and a heart-monitor graph of your win chance move by move. The same at the pearly gates. After any other death the bathroom offers the detailed stats, until you leave it again. |
| **Updates** | Warns you if a game update breaks what the mod reads, or if a newer mod version is out. |
| **Bug reports** | `Ctrl+Alt+I` fills in GitHub's bug form with the table and the advice. After a crash, a pop-up at the menu offers to report it. Nothing is sent until you submit it on GitHub. |

<table align="center">
  <tr>
    <td align="center"><img src="docs/images/expand-alternatives.gif" width="380" alt="The expanded panel with the alternative moves"><br><sub><b>v</b>: the alternatives</sub></td>
    <td align="center"><img src="docs/images/why-info.gif" width="380" alt="The info view explaining each move"><br><sub><b>i</b>: why, move by move</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/images/blind-mode.gif" width="380" alt="Blind mode: win chance and shells, no moves"><br><sub>Blind mode: odds only</sub></td>
    <td align="center"><img src="docs/images/dealers-turn.gif" width="380" alt="The dealer's turn with your win chance"><br><sub>Between turns</sub></td>
  </tr>
  <tr>
    <td align="center" colspan="2"><img src="docs/images/match-recap.gif" width="380" alt="The end-of-match recap"><br><sub>The recap</sub></td>
  </tr>
  <tr>
    <td align="center" colspan="2"><img src="docs/images/match-stats.gif" width="760" alt="Detailed match stats with the win-chance trace"><br><sub>Detailed match stats</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/images/bug-report.gif" width="380" alt="The bug report pop-up: a note typed in, the log and mods ticked, Report lit"><br><sub><b>Ctrl+Alt+I</b>: report a bug</sub></td>
    <td align="center"><img src="docs/images/crash-popup.gif" width="380" alt="The pop-up after a crash: It crashed last time, with Yes, report it lit"><br><sub>After a crash</sub></td>
  </tr>
</table>

*Two of the game's 16 achievements get no hints. **Overdose** (take the pills 10 times) would just be
a count the mod can't know from before it was installed. **Digita, Orava and Koni** (cigarettes, beer
and medicine in one turn) depends on what the item box deals, so it can't be set up.*

The overlay is a defibrillator screen in a gun-metal box: green phosphor, scanlines, shells drawn as
shells. Everything, sounds included, is made in code with no game assets. It never steals focus, except
the bug report's box once you click it to type, and its sounds follow the game's volume.

## Install

1. Download **`BuckshotAdvisorSetup.exe`** from
   [Releases](https://github.com/alexmartheze/Buckshot-Advisor-Mod/releases/latest). No .NET needed.
2. Run it and click **Install**. It finds the game in your Steam libraries.
   (If Windows says "protected your PC": *More info* > *Run anyway*.)
3. Start the game from Steam. The overlay opens and closes with it.

**Update:** run the newer setup. **Uninstall:** Windows Settings > Apps > *Buckshot Advisor*. It
removes everything, including its lines in `override.cfg`. Verifying game files in Steam does
**not** remove it. **No installer?** Use `BuckshotAdvisor-portable.zip`.

### What the install changes

None of the game's files. It adds three next to `Buckshot Roulette.exe`:

| File | Purpose |
|---|---|
| `override.cfg` | Godot reads it at start-up and loads the two scripts below. An existing one is backed up and merged. |
| `advisor_bridge.gd` | Reads the table and sends it to the advisor. |
| `advisor_launcher.gd` | Starts the advisor with the game. |

The app lives in `%LocalAppData%\Programs\Buckshot Advisor`. It doesn't conflict with mod loaders
that patch the game's exe.

### Be aware

The downloads aren't code-signed, so Windows can't tell the real ones from a copy someone has
tampered with. To stay safe:

- **Only download from this repository's
  [Releases](https://github.com/alexmartheze/Buckshot-Advisor-Mod/releases/latest) page.** Copies
  posted anywhere else (Discord, video descriptions, mod sites) may not be the real thing.
- **Check the download** against `SHA256SUMS.txt` on the same release (every release since 1.6.5 carries it). In PowerShell,
  `Get-FileHash .\BuckshotAdvisorSetup.exe` must print the same hash. With the
  [GitHub CLI](https://cli.github.com) you can also check that GitHub built it:
  `gh attestation verify BuckshotAdvisorSetup.exe --repo alexmartheze/Buckshot-Advisor-Mod`.
- **Unzip the portable zip into its own, new folder**, not straight into Downloads.
- The mod never downloads or runs anything from the internet. When it says an update is out, it
  only opens the Releases page, and a bug or crash report only opens GitHub's form.

## Hotkeys and buttons

| Key / button | Does |
|---|---|
| `Ctrl+Alt+P` | Move it to the next corner |
| `Ctrl+Alt+O` | Hide or show the overlay (while it's hidden, the other hotkeys do nothing) |
| `Ctrl+Alt+E` | Switch between original and optimized mode |
| `Ctrl+Alt+I` | Report a bug: opens GitHub's bug form with the table filled in. Add a note (up to 300 characters), the session log or the other mods found. 3 reports a match; nothing is sent until you submit it there |
| `Ctrl+Alt+Q` | Close it until the game's next start |
| **Speaker** | Mute the mod's sounds |
| **i** | Explain the moves and list the hotkeys (click one to use it). It holds still while it's open; open it again for the latest reasons |
| **Eye** | Blind mode: hide the moves, keep the odds |
| **v** / **^** | Expand or collapse the details |
| **_** | Shrink to a small tab |

While the game is minimized or behind another window, the overlay hides itself and the hotkeys do nothing.

## How it works

```
 ┌──────────── Buckshot Roulette (Godot 4.1) ─────────────┐
 │ override.cfg         loads the two scripts below       │
 │ advisor_bridge.gd    watches the table each frame      │
 │ advisor_launcher.gd  starts the advisor with the game  │
 └───────────────────────────┬────────────────────────────┘
                             │ TCP 127.0.0.1:47615
                             │ one JSON message per line
                             ▼
 ┌───────────────── BuckshotAdvisor (C#) ─────────────────┐
 │ BridgeListener ─► KnowledgeTracker ─► GameState        │
 │                                          │             │
 │ LiveMode ◄── Solver + Recommender ◄──────┘             │
 └────┬───────────────────────────────────────────────────┘
      │ statuses, advice and the recap
      │ one JSON line per update (stdin)
      ▼
 ┌────────── BuckshotAdvisor.Overlay (WinForms) ──────────┐
 │ OverlayForm + OverlayPainter: the CRT panel on top     │
 └────────────────────────────────────────────────────────┘
```

1. **Bridge** (`bridge/advisor_bridge.gd`) runs inside the game. It sends shell counts, every shot
   and its result, beer ejects, your magnifier and phone results, inverters, HP, items, cuffs and
   the game phase. While the game starts it looks for the advisor every quarter second, so the panel
   comes up fast; after that it retries every 2 seconds, and re-sends the load if the advisor starts late.
2. **Tracker** (`Core/Bridge/KnowledgeTracker.cs`) turns those events into a `GameState`: shells
   left, what's known about each, HP, items, whose turn.
3. **Live mode** (`Cli/LiveMode.cs`) solves the position on your turn, adds the reasons, and keeps
   the recap.
4. **Overlay** (`Overlay/`) is a separate window that draws it all.

## The brain

- **Expectimax search** (`Core/Solver.cs`). Every move for both sides and every way the shells can
  fall, weighted by chance. Small loads are solved exactly. Big ones go as deep as 1.5 seconds
  allows (iterative deepening, with a position cache keyed by a packed 119-bit state). If that isn't the
  whole load, it goes on in the background while the dealer loads the gun, for up to 8 seconds.
- **Rules** (`Core/Rules.cs`). Every item, the saw's double damage, cuffs, the inverter, and the
  adrenaline steal.
- **The dealer** (`Core/DealerPolicy.cs`) plays by the same rules as the game's own dealer, taken from the
  game's scripts: a coin flip on unknown shells (counts in double or nothing), saw and shoot on a known
  live, heal when hurt, look when unsure, cuff when more than one shell is left. He uses his items in the
  order they lie on the table. Only a few rare cases of what he remembers are left out.
- **Empty gun** (`Core/ReloadNormal.cs`, `Core/ReloadDon.cs`). The position is scored from the HP and
  items each side carries into the next load, with scores learned from simulated rounds.
  `Core/ReloadModel.cs` is the older score, for the old brain and for a bridge that doesn't send the
  order of the items.
- **Final round.** At 2 HP or less a side's wire is cut: it drops to 1 HP and can't heal, so
  cigarettes and medicine do nothing. Not in double or nothing. You move first after a reload and
  a side only smokes on its own turn, so the empty-gun score here counts cigarettes by whether they
  get smoked before the wire is cut.
- **Items that carry over.** After the third round of a double or nothing run the game leaves the items
  on the table if you double again. In that round the advice therefore goes by the chance to win it and
  the next one, which counts half as much, with learned worths for the items left (`Core/KeptItems.cs`).
  The win chance on the panel stays this round's.
- **Near ties** (`Core/Recommender.cs`). Within 0.1 points it prefers looking first. Within a point it
  prefers smoking when hurt, shooting a dealer on 1 HP, and putting spare cuffs on the shot. Using up an
  item only to make room for the next box has to gain at least 0.3 points. On a sure win it takes the
  fastest kill. On 1 HP, expired medicine that is needed anyway goes before everything but cigarettes.

### Going back to the old brain

The brain up to version 1.7.0 is still there. Run `BuckshotAdvisor.exe` in the app folder without the
game open, type **B** and press Enter; doing it again brings the new one back. Or type
`BuckshotAdvisor brain old` (`brain new`) in a terminal. It counts from the next time the game starts.

## How well it plays

Follow the advice every move and you win about **97 in 100** normal matches and **85 in 100** double
or nothing runs. Its pick is the best move **99 %** of the time.

**These are simulated games, not real ones.** The simulator follows the game's own scripts for the table,
the loads and the dealer. A second one, written separately, played the same, and so did the dealer in
recorded real games (28 shots, no mismatch).

### Success rate

| Mode | Matches | Won | 95 % range | Old brain (1.7.0) | No advisor |
|---|---|---|---|---|---|
| Normal | 20,000 | **97.0 %** | 96.8-97.2 % | 93.6 % | 13.7 % |
| Double or nothing | 5,000 | **84.7 %** | 83.7-85.7 % | 79.3 % | 0.5 % |

"No advisor" is a player who uses no items and shoots whoever the odds favour. The numbers
published up to 1.7.0 came from an older simulator that guessed some of the game's rules, so they can't be
compared with these.

- **Normal.** Rounds 1 and 2 are replayed if lost, so round 3 decides it. Won at the first try:
  round 1 83.5 % (no items, mostly luck), round 2 93.1 %, round 3 97.0 %.
- **Double or nothing.** All three rounds in a row: 94.4 %, 95.2 % and 94.3 % each.
  In round 3 the advice also saves items for the next run: over 5,000 runs, winning round 3 and the next
  run's first round went from 89.3 % to 92.1 %, while round 3 alone stayed about the same (94.7 % to 94.6 %).

### Accuracy

How often its move (1.5 seconds of thinking) matches the best move found with 20 seconds. Within
0.3 points of the best counts as right.

| Positions | Mode | Tested | Right | 95 % range | Cost when wrong |
|---|---|---|---|---|---|
| Everyday | Normal | 2,000 | **99.4 %** | 98.9-99.6 % | 0.60 points (max 0.97) |
| Everyday | Double or nothing | 2,000 | **98.7 %** | 98.0-99.1 % | 0.89 points (max 3.90) |
| Hard | Double or nothing | 80 | **92.5 %** | 85-97 % | 0.76 points (max 1.69) |

- **Everyday** positions are solved exactly 99.7 % of the time. Most "wrong" picks are on
  purpose: within 1 point of the best move it smokes when hurt or puts a spare pair of cuffs on the shot,
  and in round 3 of double or nothing it gives up a little to save items for the next run.
- **Hard** positions (about 3 in 1,000 in double or nothing) are 5 to 8 shells with full trays, too big to
  finish in 1.5 seconds. Only 80 were tested, so the range is wide. Normal mode has none.
- **Overall,** its move gives up under 0.04 points of win chance on average.

### Test setup

| | Normal | Double or nothing |
|---|---|---|
| **Rounds** | 3; lost round 1 or 2 is replayed | 3; any loss ends the run |
| **Health** | 2, then 4, then 6 | 2 to 4, random |
| **Items per load** | None, then 2, then 4 | 2 to 5, random |
| **Final round** | Wire cut at 2 HP or less | No wire cutting |

The table, the dealer and the loads follow the game's own files: normal rounds have fixed shell counts,
double or nothing has 2 to 8 shells a load, half live (rounded down, at least one), and each side can
only get so many of each item. Tests ran on a machine
slower than about 70% of gaming PCs (by clock speed, per the
[Steam Hardware Survey, Nov 2026](https://store.steampowered.com/hwsurvey/processormfg/)), so a
faster PC only does better.

## Frame rate

Tested on a slow laptop, roughly in the slowest 10 % of PCs in the [Steam Hardware Survey, Nov 2026](https://store.steampowered.com/hwsurvey). Frame rate compared with the game without the mod, over the waiver, normal mode and double or nothing:

| Mode | Frame rate |
|---|---|
| Original | 14.9 % lower |
| Optimized (`Ctrl+Alt+E`) | 11.1 % lower |

*Note: on faster PCs the gap would be smaller. Measured around version 1.6.5, before the new brain.*

## Fair play

- **Single player only.** It stays quiet in multiplayer.
- **Only what you can see.** Never the hidden shell order or what the dealer learns. Results come
  from the health counter, ejected shells and on-screen text. It counts cards; it doesn't see
  through them.
- **Local only.** The bridge talks to `127.0.0.1`. The only network call is one check for a newer
  release.
- **No game files** are in this repo or the downloads.

## Building from source

.NET 10 SDK or Visual Studio 2026. From `BuckshotAdvisor/`:

```powershell
dotnet build BuckshotAdvisor.slnx
dotnet test Tests/BuckshotAdvisor.Tests.csproj
dotnet run -- install      # puts your build into the game, like the installer
```

The numbers in [How well it plays](#how-well-it-plays) come from the bench:
`dotnet run -c Release --project Bench -- success --mode normal --matches 5000`
(or `accuracy`, and `--mode don` for double or nothing).

## Project layout

```
BuckshotAdvisor/
  Core/          the brain, no UI (state, rules, solver, dealer, recommender, explainer, bridge)
  Cli/           live mode, the recap, setup and simulate
  Installer/     puts the bridge in the game and takes it out cleanly
  Overlay/       the overlay window (WinForms)
  Launcher/      starts the advisor with the game, without a console window
  Bench/         simulated matches and accuracy checks
  Tests/         xUnit tests
bridge/          the script that runs inside the game
tools/           Godot tests for that script, and the program that made the overlay's sounds
packaging/       the installer and release build
```

## Limits

- The biggest positions (8 shells, full trays) can still be too much to search to the end, even with the
  extra time while the dealer loads. Then the advice looks a few shots ahead.
- After the gun empties, the next load is scored, not searched.
- No multiplayer.

## License

[GNU GPL v3.0](LICENSE): use, change and share it freely, as long as what you share stays open under
the same license and keeps the credit. Copyright © 2026 Møth. The VT323 font is under the SIL Open
Font License and the Rock Salt font under the Apache License 2.0. Buckshot Roulette belongs to its
developers.
