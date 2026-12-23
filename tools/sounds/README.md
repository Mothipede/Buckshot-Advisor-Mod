# The overlay's sounds

The sounds in `BuckshotAdvisor/Sounds/` are made in code: sine waves, noise, filters and a bit of
distortion, with no recorded samples, so there is nothing to license. They were picked by ear over a
few rounds of prototypes:

1. `1_first_round.py` to `4_plate_gone.py` each write a round of prototypes into a folder given as the
   only argument (`python3 1_first_round.py out/`). They need numpy.
2. `5_pick_and_level.py` takes the picks from those folders (rounds 2 to 4 in their own subfolders),
   sets each one's level, and writes the final files plus a preview of them all in order
   (`python3 5_pick_and_level.py out/ final/`). They were then renamed to the names in
   `BuckshotAdvisor/Core/Overlay/Sounds.cs`.

`6_metal_screw_turn.py` writes a fourth round of screw-turn prototypes (two takes each), metal
scrapes and bites to replace the first ratchet (`python3 6_metal_screw_turn.py out/round-4/`). The scrape
(C) and grind (D) first takes are the two screw turns.

The levels are baked into the files. In the game they also play at the game's own volume. `lucky.wav` and
`unlucky.wav` were later turned down 5% (peaks 4374 to 4155 and 4957 to 4709); the script's levels for them
(0.1425 and 0.1615, from 0.15 and 0.17) match that.

`7_popup_blip.py` writes the pop-up blip prototypes, already levelled, and a preview of each one
followed by the button tick (`python3 7_popup_blip.py out/ ../../BuckshotAdvisor/Sounds/button-1.wav`).
A second round in `round-2/` takes the low pager (D) much deeper, and a third in `round-3/` plays those twice ("duh-dun"). Round 4 (`round-4/`) makes the second hit higher, gliding up
("duh, din"). Round 6 (`round-6/`) gives that one a rolling-R growl, and round 7 (`round-7/`) is a deeper,
rounder "dun, din" with a low growl; its second take (147 Hz, growl) is `popup.wav`.

`8_hover_tick.py` writes `hover-tick.wav`, already levelled at about a quarter of the button ticks' peak: the tiny tap the
stats window plays as the hover moves from move to move, and every button and shell plays as the mouse comes onto it (`python3 8_hover_tick.py out/`).

`9_mechanical_clicks.py` writes mechanical click prototypes for the cheat board, all noise and nothing pitched
(`python3 9_mechanical_clicks.py out/ ../../BuckshotAdvisor/Sounds/`). `10_board_clicks.py` builds on them and
writes the board's final clicks, already levelled (`python3 10_board_clicks.py out/ ../../BuckshotAdvisor/Sounds/`):
its two snap takes are `switch-snap-1.wav` and `switch-snap-2.wav`, played as the switch flips, with a 47 ms gap
before the crackle; its button C, the cheap dome, is `put-back-press.wav` (pressed) and `put-back-release.wav` (let go,
with a 30 ms gap before the reverse clang).
