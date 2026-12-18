# Everything it does

[Back to the README](../README.md)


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
| **Results** | In simulated matches against the mod's own copy of the dealer (not real games), following the advice wins 97.4 % of normal matches and 80.5 % of double or nothing runs. See [How well it plays](how-well-it-plays.md). |

The overlay looks like a defibrillator screen in a gun-metal box: green phosphor text, scanlines,
charges as lightning bolts, shells drawn as shotgun shells. It's all drawn in code (VT323 font, SIL
Open Font License), with no game assets. It never takes focus from the game, hides when the game
isn't in front, and scrolls with the mouse wheel when it's taller than your screen.

It has a few quiet sounds (buttons, a blip when a pop-up comes up, lucky and unlucky shots, and a couple of surprises), also made
in code, with no recorded samples (see `tools/sounds`). They follow the game's own volume: turn the game down or mute it and
they go with it. There's no separate slider (the speaker button mutes them).

## Update, uninstall and the portable version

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

## What the install changes

None of the game's own files. It adds three files next to `Buckshot Roulette.exe`:

| File | Purpose |
|---|---|
| `override.cfg` | A settings file Godot reads at start-up. It loads the two scripts below. An existing one is backed up and merged; uninstalling takes out only the advisor's lines. |
| `advisor_bridge.gd` | Reads what's on the table and sends it to the advisor. |
| `advisor_launcher.gd` | Starts the advisor with the game. |

The app itself lives in `%LocalAppData%\Programs\Buckshot Advisor`. It shouldn't need, or conflict
with, the community mod loaders that patch the game's exe.

