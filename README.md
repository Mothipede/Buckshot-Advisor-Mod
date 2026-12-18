# Buckshot Advisor Mod

**A 'card-counting' coach for Buckshot Roulette.** It reads what you can see on the table, works out
every line of play to the end of the load, and tells you the move with the best chance of winning,
with the reasons.

*By Møth.* Single player, Steam version, Windows.

```
> SHOOT YOURSELF, THEN USE HANDSAW, THEN SHOOT THE DEALER        WIN 82.0 %
  Next shell: 32 % live   [?][L][?]
```

## What it does

- **Advice.** On your turn: the best move and your chance of winning with it.
- **Odds.** The chance the next shell is live, and what's known about each shell.
- **Why.** The **i** button explains each move; **v** shows the other moves.
- **Companion.** Between turns it walks you through the match, and points out Steam achievements
  you can earn right then.
- **Luck and recap.** Flags lucky and unlucky shots, and at the end shows how often you followed
  the advice, with a detailed win-chance graph of the match.
- **Update checks.** Warns you if a game update breaks it, or a newer version of the mod is out.

*It hints at 14 of the game's 16 Steam achievements. The two left out are **Overdose** (take the
double or nothing pills 10 times): it would only be a running count, and the mod can't see the
times you took them before it was installed, so the count would be wrong. And **Digita, Orava and
Koni** (cigarettes, beer and expired medicine in one turn): you can't set it up, since it depends
on what the item box hands out, so the only hint would be a "2 of 3" count that comes up all the
time.*

In simulated matches, following the advice wins **97 %** of normal matches and **80 %** of double
or nothing runs ([details](docs/how-well-it-plays.md)).

The overlay looks like a defibrillator screen: green phosphor text, scanlines, shells drawn as
shotgun shells. It's all drawn in code, with no game assets, and never takes focus from the game.
Its few quiet sounds follow the game's volume. [Everything it does](docs/features.md)

## Install

1. Download **`BuckshotAdvisorSetup.exe`** from the
   [Releases page](https://github.com/alexmartheze/Buckshot-Advisor-Mod/releases/latest).
2. Run it and click **Install**. It finds the game for you. (If Windows says "Windows protected
   your PC", click *More info* > *Run anyway*.)
3. Start Buckshot Roulette from Steam. The overlay starts and closes with the game.

Nothing else to install. **Update** by running a newer setup. **Uninstall** from Windows Settings >
Apps > *Buckshot Advisor*; it removes everything. No installer? Use `BuckshotAdvisor-portable.zip`.
It changes none of the game's own files ([what it adds](docs/features.md#what-the-install-changes)).

## Hotkeys and buttons

| Key / button | Does |
|---|---|
| `Ctrl+Alt+O` | Hide or show the overlay |
| `Ctrl+Alt+P` | Move it to the next corner |
| `Ctrl+Alt+Q` | Close the advisor until the game's next start |
| **Speaker** | Mute the mod's sounds |
| **i** | Why each move scores what it does |
| **Eye** | Blind mode: hides the moves, keeps the odds |
| **v** / **^** | Show or hide the other moves and details |
| **_** | Shrink to a small tab |

## Fair play

- **Single player only.** In multiplayer it stays quiet.
- **It only reads what you can see.** Never the hidden shell order. It counts cards; it doesn't see
  through them.
- **Your PC only.** It never talks to the network, apart from one check for a newer release.
- **No game files are included.**

## Limits

- Big positions (8 shells, full trays) are searched a few shots deep, not to the end, so those
  numbers are rougher. Small loads are exact.
- The numbers above come from simulated games against the mod's own copy of the dealer, not from
  real games.

## More

- [How it works](docs/how-it-works.md): the bridge, the overlay and the search behind the advice
- [How well it plays](docs/how-well-it-plays.md): the full test results
- [Building from source](docs/building.md): build, tests, the bench and the project layout

## License

[GNU General Public License v3.0](LICENSE). Copyright © 2026 Møth. The VT323 font is under the SIL
Open Font License. Buckshot Roulette belongs to its developers; no game files are included.
