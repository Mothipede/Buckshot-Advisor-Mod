# Buckshot Advisor Mod

**A 'card-counting' coach for Buckshot Roulette.** It reads what you can see on the table, works out
every line of play to the end of the load, and tells you the move with the best chance of winning,
with the reasons.

*By Møth.* Single player, Steam version, Windows.

```
> SHOOT YOURSELF, THEN USE HANDSAW, THEN SHOOT THE DEALER        WIN 82.0 %
  Next shell: 32 % live   [?][L][?]
```

---

## Contents

- [What it does](#what-it-does)
- [Install](#install)
- [Hotkeys and buttons](#hotkeys-and-buttons)
- [How it works](#how-it-works)
- [The brain](#the-brain)
- [How well it plays](#how-well-it-plays)
- [Fair play](#fair-play)
- [Building from source](#building-from-source)
- [Project layout](#project-layout)
- [Limits](#limits)
- [License](#license)

---

## What it does

| | |
|---|---|
| **Advice** | On each of your turns: your best move (shoot, item, adrenaline steal, saw or cuffs with a shot) and your chance of winning with it. Where it doesn't matter who you shoot, it says "Shoot yourself / the dealer". |
| **Odds** | The chance the next shell is live, and what is known about each shell (red live, blue blank, `?` unknown). Point at a shell, either side's charges or the win meter for a small box with the exact value ("Current round is live", "Health 3/4", "90.07% win chance"). |
| **Why** | The **i** button explains each move: what can happen, how likely it is, and your chance after each outcome. **v** shows the other moves ("If you do this instead"). |
| **Companion** | Between turns it walks you through the match: the intro, the waiver, the item box (with a "2 of 4 picked" counter), the dealer's turn (shells left and the live chance), the final round's cut wire, revives, double or nothing. Where a Steam achievement can be earned it adds a small note with the name Steam shows and "(Steam achievement)" under it, unless Steam says you have it ("if you don't have it" when Steam doesn't answer): "High Rollers" (the leaderboard) and "Chasing Losses" (the pills) in the restroom, "Soak It In" in the club, "Name Taken" on the waiver, "70K", "Nope!", "140K" and "1000K" on the double or nothing screen, and "Know When To Quit" through a run started over 1,000,000. On your turns, above the moves that aren't advice: "Bronze Gates" in the last round, "Coin Flip" when live and blank are even, "Why?" and "Going Out With Style!" with the magnifying glass or the handsaw, and "Full House" when you're 2 kinds of item or fewer short of all 9. Several notes share one "(Steam achievements)" line. |
| **Luck** | A shot that goes the unlikely way (3 in 10 or less) flashes "Lucky." or "Unlucky.", for you and for the dealer. Not for a dealer that knew the shell (he looked with his magnifier, or inverted it). |
| **Recap** | At the end of a match: how often you followed the advice, and the lucky and unlucky shots for you and the dealer. |
| **Detailed stats** | A button under the recap opens a window in the middle of the screen: your win chance through the match as a heart-monitor trace (its highest and lowest points marked), and a line per move saying whether you followed the advice, any luck, and how far your chance moved. Point at a spot on the trace for that move's whole advice and win chance. The table is wide enough for the longest advice, and repeated luck reads "Dealer lucky x3". Moves played with blind mode on are ticked in the table and shaded on the trace. A long match's table scrolls with the wheel, and a Taller button at the bottom gives it more room. Drag the window anywhere; its own [_] button shrinks it to a small tab like the panel's. The same button, now reading Hide detailed stats, closes it. Only the match just played: nothing is saved. |
| **Game updates** | If a game update changes what the mod reads, a pop-up over the game says the advice may be off or blank until the mod is updated. **Acknowledge** closes it. |
| **Mod updates** | At start-up the overlay asks GitHub once for the newest release. A small check after the version means you're up to date; an amber arrow means a newer version is out, and a pop-up says so once per launch (**Get it** opens the releases page, **Later** closes it). It never shows at the same time as the game-update pop-up: if both are due, this one comes first and the game warning follows once it's closed. The check says nothing if you're offline. |
| **Results** | In simulated matches against the mod's own copy of the dealer (not real games), following the advice wins 97.4 % of normal matches and 80.5 % of double or nothing runs. See [How well it plays](#how-well-it-plays). |

The overlay looks like a defibrillator screen in a gun-metal box: green phosphor text, scanlines,
charges as lightning bolts, shells drawn as shotgun shells. It's all drawn in code (VT323 font, SIL
Open Font License), with no game assets. It never takes focus from the game, hides when the game
isn't in front, and scrolls with the mouse wheel when it's taller than your screen.

It has a few quiet sounds (buttons, a blip when a pop-up comes up, lucky and unlucky shots, and a couple of surprises), also made
in code, with no recorded samples (see `tools/sounds`). They follow the game's own volume: turn the game down or mute it and
they go with it. There's no separate slider (the speaker button mutes them).

## Install

No terminal, no Visual Studio and no .NET to install: the .NET runtime is built into the app, so
it works whether or not your PC already has .NET.

1. Download **`BuckshotAdvisorSetup.exe`** from the
   [Releases page](https://github.com/alexmartheze/Buckshot-Advisor-Mod/releases/latest).
2. Double-click it and click **Install**. It finds the game in your Steam libraries (or asks for
   the folder).
3. Start Buckshot Roulette from Steam. The overlay starts with the game and closes with it.

> Windows may say "Windows protected your PC" because the download isn't signed by a company.
> Click *More info* > *Run anyway*.

> Next the Buckshot Advisor setup wizard opens: click **Install**, wait a few seconds while it
> installs, then click **Finish**.

**Update:** run the newer setup, ideally with the game closed. It brings everything up to that
version. If the advisor's overlay is open, the setup closes it first; restart the game afterwards
to get the new version.

**Uninstall:** Windows Settings > Apps > Installed apps > *Buckshot Advisor* > Uninstall. The mod's
files and its lines in `override.cfg` are taken out of the game folder (anything else added to that
file since, such as another mod's lines, stays), and the app and its data (`%LocalAppData%\BuckshotAdvisor`,
with the session log, the remembered game folder, the overlay's corner and the mute setting) are deleted, so nothing is left behind. (Verifying the game files in Steam does **not** remove the mod.)

**No installer?** Download `BuckshotAdvisor-portable.zip`, unzip it and double-click
`BuckshotAdvisor.exe`. It installs to `%LocalAppData%\Programs\Buckshot Advisor`; run it again to
update or uninstall. It doesn't update while the game is open: it says so and asks you to close it.

### What the install changes

None of the game's own files. It adds three files next to `Buckshot Roulette.exe`:

| File | Purpose |
|---|---|
| `override.cfg` | A settings file Godot reads at start-up. It loads the two scripts below. An existing one is backed up and merged; uninstalling takes out only the advisor's lines. |
| `advisor_bridge.gd` | Reads what's on the table and sends it to the advisor. |
| `advisor_launcher.gd` | Starts the advisor with the game. |

The app itself lives in `%LocalAppData%\Programs\Buckshot Advisor`. It shouldn't need, or conflict
with, the community mod loaders that patch the game's exe.

## Hotkeys and buttons

| Key / button | Does |
|---|---|
| `Ctrl+Alt+O` | Hide or show the overlay |
| `Ctrl+Alt+P` | Move it to the next corner (it stays there next time) |
| `Ctrl+Alt+Q` | Close the advisor until the game's next start |
| **Speaker** | Mute every sound of the mod but the GOD hum; press again to bring them back (it stays as you left it next time) |
| **i** | How the numbers work, and why each move scores what it does (press again to close) |
| **Eye** | Blind mode: hides the moves (best move, the dealer's likely move, the other moves and their reasons) and keeps your chance to win, the shell counts and the next-shell %. The eye gets a stripe through it and **v** is dulled and can't be clicked until you press the eye again (**v** is also dulled when no advice is up, and at the recap) |
| **v** / **^** | Expand: charges, shell counts and the other moves; collapse again |
| **_** | Shrink to a small tab; click the tab to bring it back |
| Mouse wheel | Scroll a view that's taller than the screen, or drag the scroll bar |

## How it works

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

## How well it plays

In short: in simulated matches, if you follow the advice on every move, you win about **97 in 100**
normal matches and **4 in 5** double or nothing runs. Its pick is the best move **98 %** of the time.
Real games can go worse than this: see the note below.

**These numbers come from simulated games, not real ones.** The player follows the advice on every
move, and the dealer is the advisor's own copy of the game's dealer logic (`Core/DealerPolicy.cs`).
So the numbers hold only as long as that copy plays like the real dealer, and they assume you
follow every move as shown. They are not measured from real games. Shells and items are dealt at
random, the way the game deals them. To run the tests yourself, see
[Building from source](#building-from-source).

### Success rate

The share of whole matches you win by always following the advice.

| Mode | Matches played | Won | 95 % range |
|---|---|---|---|
| Normal | 5,000 | **97.4 %** | 96.9-97.8 % |
| Double or nothing | 5,000 | **80.5 %** | 79.4-81.6 % |

- **Normal.** Losing round 1 or 2 only means playing it again (the defibrillator brings you back),
  so the match is decided in round 3. Rounds won at the first try: round 1 77.4 %, round 2 94.2 %,
  round 3 97.4 %. Round 1 has no items, so there's little to decide and it's mostly luck.
- **Double or nothing.** You have to win all three rounds in a row: 92.7 %, 93.5 % and 92.9 % each.
- **Without the advisor.** For comparison, a player who uses no items and shoots whoever the odds
  favour wins 20.1 % of normal matches and 0.8 % of double or nothing runs (4,000 of each).

### Accuracy

How often the move it shows, worked out in its usual 1.5 seconds, is the best move according to a
search that gets 20 seconds. A move counts as right when its chance of winning is within 0.3 points
of the best one, which is closer than the search can tell apart. The positions are taken from
simulated matches.

| Positions | Mode | Tested | Right | 95 % range | When it's wrong, you lose on average |
|---|---|---|---|---|---|
| Everyday | Normal | 2,000 | **98.4 %** | 97.8-98.9 % | 0.62 points (at most 0.98) |
| Everyday | Double or nothing | 2,000 | **98.7 %** | 98.0-99.1 % | 0.64 points (at most 1.05) |
| Hard | Normal | 100 | **96 %** | 90-98 % | 0.49 points (at most 0.64) |
| Hard | Double or nothing | 100 | **94 %** | 88-97 % | 0.55 points (at most 0.99) |

- **Everyday positions.** In 99.7 % of them or more, 1.5 seconds is enough to solve the load to
  the end, so the numbers are exact. The few "wrong" picks are on purpose: when using a magnifier or
  phone scores within 1 point of the best move, the advisor looks first. Seeing the shell is worth
  more in practice than a fraction of a point on paper.
- **Hard positions.** The rare ones, fewer than 3 in 1,000, where 1.5 seconds isn't enough to search
  to the end of the load: 5 to 8 shells with full trays. The pick is still right most of the time,
  and a wrong one costs about half a point of win chance. With only 100 positions each, these two
  rows are rough: the ranges are wide. These are a harder set than the ones 1 second
  can't solve, so compare the two budgets on the same positions (`--compare`): on 200 double or
  nothing positions that 1 second can't solve, 1.5 seconds is right 89.0 % of the time against
  86.5 %, and gives up 0.084 points on average against 0.112.
- **Overall,** the move it shows gives up less than 0.02 points of win chance on average.

### How the matches are set up

| | Normal | Double or nothing |
|---|---|---|
| **Rounds** | 3; a lost round 1 or 2 is replayed | 3; losing any round ends the run |
| **Health** | 2, then 4, then 5 | 2 to 4 each round, at random |
| **Items per load** | None, then 2, then 4 | 2 to 5, at random |
| **Final round** | Wire cut at 2 HP or less | No wire cutting |

- **Shells.** Each load has 2 to 8 shells. Half are live (rounded down), and there's always at least
  one live.
- **Items.** Each item is equally likely, up to the 8 slots. No handsaw in the first load of a round
  that starts on 2 HP.
- **Guesses.** The game's own scripts don't contain the campaign's shell counts for each load, or any
  limits on how many of one item can be dealt. So normal mode uses the double or nothing shell rule
  above for every load, and every item is allowed. The round 3 health of 5 comes from player guides.
- **Speed.** The tests ran on a machine slower than most gaming PCs. A faster PC searches deeper in
  its second, so hard positions can only get better.

## Fair play

- **Single player only.** In multiplayer the bridge stays quiet.
- **It only reads what you can see.** It never reads the hidden shell order, nor anything the dealer
  learns from his own magnifier or phone. A shot's result comes from the health counter, a beer's
  from the ejected shell, and your phone result from the text on screen. It counts cards; it
  doesn't see through them.
- **Your PC only.** The bridge talks to `127.0.0.1`, never the network.
- **No game files are included** in this repository or the downloads.

## Building from source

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
isn't part of the downloads. These are the runs behind [How well it plays](#how-well-it-plays):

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

## Limits

- Big positions (8 shells, full trays) are searched a few shots deep, not to the end, so those
  numbers are rougher. Small loads are exact.
- After the gun empties, the next load is scored from HP and items, not searched shell by shell.
- Multiplayer isn't supported.

## License

Buckshot Advisor is free software under the [GNU General Public License v3.0](LICENSE): you can
use, change and share it, as long as anything you share that's built from it stays open under the
same license and keeps the credit. Copyright © 2026 Møth.

The VT323 font is under the SIL Open Font License (`BuckshotAdvisor/Overlay/Fonts/VT323-OFL.txt`).
Buckshot Roulette belongs to its developers; no game files are included.
