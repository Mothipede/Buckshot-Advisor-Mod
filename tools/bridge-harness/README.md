# Bridge harness

Checks `bridge/advisor_bridge.gd` in a real (headless) Godot 4.1, the engine the game runs on,
against a fake table. The fake nodes in `scripts/` have the same script paths and field names as
the game's (`res://scripts/RoundManager.gd` and the rest), so the bridge finds and reads them as it
would in the game. `main.gd` plays the advisor's side: it listens on the advisor's port, moves the
fake game along and checks the lines the bridge sends.

    tools/bridge-harness/run.sh /path/to/Godot_v4.1.4-stable_linux.x86_64

Scenarios (each prints PASS or FAIL):

- `empty_first`: a round won with shells left, then the next load the way the game does it (an
  empty gun first). One load message, followed by the whole table (cuffs and saw kept).
- `replace`: the same, but the new shells replace the old ones directly, and there are fewer of
  them than were left. Bridges before protocol 6 missed this load.
- `replace_same`: as many new shells as were left. Also missed before protocol 6.
- `bathroom`: the table is found before the dealer has sat down, when the game hasn't filled its
  list of rounds yet. That is the game as it is, so the bridge must not report anything missing
  (bridges with protocol 6 reported `RoundClass` here).
- `missing_fields`: the dealer's node has lost its script, as after a game update that renamed
  things. The bridge says which fields are missing (`{"type":"compat",...}`).
- `late_advisor`: the advisor starts listening 1.3 s after the game. The bridge must connect within
  0.6 s of that (it retries every 0.25 s until the advisor first answers), not after up to 2 s.
- `reconnect`: the connection drops mid-load and comes back. Right after its hello the bridge
  says how many lines the replay of the load so far is (`{"type":"replay","count":N}`, protocol 7),
  then sends exactly those lines again.

- `box_full_midway`, `box_last_pick_fills`, `box_full_from_start`: the item box while the player's
  8 slots fill up. Out of space (`ItemsFull`) is sent only while the box still has items for the
  player, and stays until the box is put away; a last pick that fills the eighth slot is just
  `Items`. The picks (`"1/3"`) never go over the round's allowance.

- `state_changes`: the table line (`{"type":"state",...}`). Each change (HP, cuffs, saw, double
  or nothing, an item added or used, the same items in another order) sends exactly one state line,
  holding the new value; frames with nothing changed send none.

- `aim`: the player turning the gun on themselves is said at once (`{"type":"aim",...}`, protocol 14),
  before the shell leaves; no other shot is, and a reconnect doesn't repeat it.

- `pills_yes`, `pills_no`: the answer to double or nothing's pills. A yes sends `PillsTaken` within a
  few frames, then `Door` once the game has taken them; a no, or picking up the bottle, sends nothing.

- `heaven`: with the table gone, the death scene sends no phase and the gates (`heaven.tscn`) send `Heaven`.

Every scenario also checks that a shell leaving the gun or being inverted (the array changing in
place) is never taken for a load. Not run by CI, which has no Godot.
