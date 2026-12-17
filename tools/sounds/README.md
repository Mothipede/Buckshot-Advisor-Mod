# The overlay's sounds

The sounds in `BuckshotAdvisor/Sounds/` are made in code: sine waves, noise, filters and a bit of
distortion, with no recorded samples, so there is nothing to license. They were picked by ear over a
few rounds of prototypes:

1. `1_first_round.py` to `4_plate_gone.py` each write a round of prototypes into a folder given as the
   only argument (`python3 1_first_round.py out/`). They need numpy.
2. `5_pick_and_level.py` takes the picks from those folders (rounds 2 and 3 in their own subfolders),
   sets each one's level, and writes the final files plus a preview of them all in order
   (`python3 5_pick_and_level.py out/ final/`). They were then renamed to the names in
   `BuckshotAdvisor/Core/Overlay/Sounds.cs`.

The levels are baked into the files. In the game they also play at the game's own volume.
