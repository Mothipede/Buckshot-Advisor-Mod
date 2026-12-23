# advisor_bridge.gd - Buckshot Roulette advisor bridge (Godot 4.1 autoload).
#
# Loaded by the game through override.cfg ([autoload] AdvisorBridge="*<path to this file>").
# It never edits the game's scripts or nodes: it only watches them and sends what the player can
# see on screen to the advisor at 127.0.0.1:47615, one JSON object per line.
#
# Public info only:
#   - shell counts as the game shows them at load, and each shell's colour as it leaves the gun
#     (a shot's result is read from the health counter, a beer's from the ejected shell)
#   - the player's OWN magnifier and burner phone results, read from what is drawn on screen
#   - HP, items on the table, handcuffs, sawed-off barrel, whose turn it is, and how many items the
#     game counts as used this turn
# It never sends the hidden shell order or what the dealer learns with his own items, with one
# exception the player has to ask for: cheat mode. Only after the advisor sends
# {"type":"cheat","on":true} does the bridge send the real shell order ({"type":"shells",...}, see
# _watch_cheat). Every new connection starts with cheat mode off.
#
# Singleplayer only. Multiplayer uses different scripts (and up to 4 players); there the bridge
# says hello with mode "unsupported" and stays quiet.
#
# It also says where the player is in the intro and the match ({"type":"phase","phase":"Door"},
# {"type":"phase","phase":"RoundWon","round":1}, see _watch_phase), so the advisor can keep them
# company from the menu to the cash.
#
# On some phases and on the player's turns it also says which of the Steam achievements that can be
# earned there the player has ("achieved", see ACHIEVEMENTS), so the advisor can point out the ones
# still missing.
#
# It also sends the game's volume ({"type":"volume","level":0.8}, see _watch_volume), so the
# overlay's few sounds are as loud as the game is, muted with it, with no slider of their own.
#
# And it checks that the game still has the scripts and fields it reads (see _check_game): after a
# game update that renamed any of them it says {"type":"compat","missing":[...]}, and the advisor
# warns the player that its advice may be off or blank.
#
# It draws nothing in the game. The only thing it reads back is the cheat switch above. The advice
# shows in the advisor's own overlay window.
#
# Safety: GDScript has no try/catch, so every lookup goes through get() and is_instance_valid(),
# nothing here calls game functions that change state, and sending never blocks the game.
extends Node

const HOST := "127.0.0.1"
const PORT := 47615
const RETRY_SECONDS := 2.0
# Until the advisor first answers: it starts together with the game and is usually listening within
# a second, so look for it often then, and its panel moves on from the splash line without a wait.
const QUICK_RETRY_SECONDS := 0.25
const QUICK_RETRY_FOR := 30.0   # seconds after the game starts; after that (or once connected) RETRY_SECONDS
# A connect to a closed port on this PC can hang for about 2 s on Windows before it is refused. While
# retrying quickly, an attempt still pending after this long is dropped and a fresh one made.
const QUICK_CONNECT_WAIT := 0.5
const PROTOCOL_VERSION := 14    # 4: the cheat switch (reads {"type":"cheat"} back, sends "shells"); 5: "volume"; 6: "compat"; 7: "replay"; 8: "cash" on DoubleOrNothing; 9: "achieved", "doubled"; 10: "achieved" on Door and Table; 11: "usedThisTurn" and "achieved" on turn; 12: "playerTray", "dealerTray" and "loadIndex"; 13: "itemsCarryOver"; 14: "aim", the "PillsTaken" and "Heaven" phases
const MAX_INBOX := 4096          # bytes; the advisor only ever sends short cheat lines
const MAX_REPLAY := 500          # messages kept since the last load, re-sent after a reconnect
const MAX_OUTBOX := 256 * 1024   # bytes; if the advisor stops reading, drop the connection

# Game item names -> the advisor's item names.
const ITEM_NAMES := {
	"magnifying glass": "MagnifyingGlass", "cigarettes": "Cigarettes", "beer": "Beer",
	"handsaw": "Handsaw", "handcuffs": "Handcuffs", "burner phone": "BurnerPhone",
	"inverter": "Inverter", "adrenaline": "Adrenaline", "expired medicine": "ExpiredMedicine",
}

# Shotgun animations (ShotgunShooting.gd / DealerIntelligence.gd) -> [shooter, target].
const SHOT_ANIMATIONS := {
	"player shoot self": ["Player", "Player"], "player shoot dealer": ["Player", "Dealer"],
	"enemy shoot self": ["Dealer", "Dealer"], "enemy shoot player": ["Dealer", "Player"],
}

# ---- connection ----
# The TCP link to the advisor.
var _peer := StreamPeerTCP.new()
# Seconds until the next connect attempt.
var _retry_in := 0.0
# Connected last frame (to notice a drop or a fresh connect).
var _was_connected := false
var _ever_connected := false            # the advisor has answered at least once since the game started
var _uptime := 0.0                      # seconds since the game started (see QUICK_RETRY_FOR)
var _connecting_for := 0.0              # how long the current attempt has been pending
var _outbox := PackedByteArray()        # bytes waiting to be sent, flushed a bit every frame
var _since_load: Array[String] = []     # replayed on reconnect so the advisor catches up
var _inbox := ""                        # what the advisor sent, up to the next newline

# ---- the game's volume (see _watch_volume; the advisor's side: VolumeMessage in BridgeMessages.cs, Sounds.cs) ----
const VOLUME_SECONDS := 0.25  # how often to look
const VOLUME_RESEND := 10.0   # and how often to say it again anyway, in case a line got lost
var _volume_in := 0.0
var _volume_sent := -1.0      # the level last sent; -1: send it again (a new connection)
var _volume_resend_in := 0.0

# ---- cheat mode (asked for by the advisor, see LiveMode.SetCheat; off on every new connection) ----
var _cheat := false
var _cheat_order = null       # the shell order last sent, so it is only sent when it changes

# ---- game compatibility (see _check_game; the advisor's side: CompatMessage in BridgeMessages.cs) ----
# Every game script the bridge finds by path, and the fields it can't do without: the ones the
# advice is built from (health, shells, items, cuffs, saw, whose turn) and the ones that say who
# shot and what was used. The walkthrough's many smaller reads are left out: if one of those goes,
# a status line is missed, not the advice. Checked against the game's own scripts (RoundManager.gd
# and the rest); a game update that renames any of these makes the bridge partly blind.
const REQUIRED_SCRIPTS := [
	"res://scripts/RoundManager.gd", "res://scripts/ShellSpawner.gd", "res://scripts/ItemManager.gd",
	"res://scripts/ItemInteraction.gd", "res://scripts/DealerIntelligence.gd", "res://scripts/ShotgunShooting.gd",
	"res://scripts/BurnerPhone.gd", "res://scripts/ShellExamine.gd", "res://scripts/MenuManager.gd",
]
# Fields per node, keyed by the name the "missing" list uses (see _check_fields).
const REQUIRED_FIELDS := {
	"RoundManager": ["health_player", "health_opponent", "roundArray", "currentRound", "shellSpawner",
		"itemManager", "dealerAI", "playerCuffed", "dealerCuffed", "barrelSawedOff",
		"currentShotgunDamage", "deskUI_shotgun", "endless", "playerData"],
	"ShellSpawner": ["sequenceArray"],
	"ItemManager": ["itemSpawnParent", "interaction"],
	"ItemInteraction": ["animator_playerHands", "shellEject_player", "stealing"],
	"DealerIntelligence": ["animator_shotgun", "shellEject_dealer"],
	"RoundClass": ["amountLive", "amountBlank", "startingHealth"],
}
var _missing: Array[String] = []  # what the game lacks, "RoundManager.gd" / "RoundManager.health_player"
var _round_checked := false  # this table's RoundClass fields were checked (see _check_round)

# ---- game nodes (found at runtime by script path) ----
var _rm: Node            # RoundManager: HP, cuffs, saw, rounds, the desk UI
var _spawner: Node       # ShellSpawner: sequenceArray, read for its SIZE only
var _items: Node         # ItemManager: itemSpawnParent holds every item on the table
var _ai: Node            # DealerIntelligence
var _interaction: Node   # ItemInteraction: the player's hands
var _dialogue: Node      # Dialogue used by BurnerPhone
var _examiners: Array[Node] = []  # ShellExamine: the shell the player's magnifier shows
# Seconds until the next search for the game's nodes.
var _search_in := 0.0
# "singleplayer" or "unsupported", sent in the hello.
var _mode := ""

# ---- what we saw last frame ----
var _shell_count := 0
# ShellSpawner.sequenceArray of the last load. Every load gets a new array (ShellSpawner.SpawnShells
# assigns a fresh one), while shots, beers and inverters change it in place: so a new array is a new
# load, even when it holds no more shells than the last one had left (see _watch_shells).
var _load_shells = null
var _on_table := {}           # item node -> [side, item]
var _inventory := {}          # "Player"/"Dealer" -> { item: count }
var _trays := {"Player": [], "Dealer": []}  # the same items in the order the game keeps them, which the dealer uses his by
# The last state message sent, so an unchanged one isn't sent again. Kept as the message itself and
# compared by value (== on a Dictionary compares contents, nested ones too, in any key order), so a
# frame where nothing changed costs no JSON text. Its item counts are _inventory's own dictionaries,
# safe to keep because _read_table makes new ones instead of editing them. Empty: send the next one.
var _last_state := {}
# The desk (the player's turn UI) was showing last frame.
var _desk_visible := false

# ---- things in progress ----
var _pending_shot := {}       # shooter, target, hp_before, damage, sent
var _beer_by := ""            # who is drinking a beer right now
var _await_magnifier := 0.0   # seconds left to catch the player's magnifier result
var _await_phone := 0.0       # seconds left to catch the player's burner phone message
var _phone_texts := {}        # every message the phone can show -> [position, shell]
var _adrenaline_by := ""      # side that used adrenaline and may be about to steal
# Seconds left to catch the steal after adrenaline.
var _adrenaline_wait := 0.0
var _medicine := {}           # message, hp_before, wait

# ---- walkthrough: the intro, then the match (see _watch_phase) ----
const PHASE_SECONDS := 0.25   # how often to look
# The intro's phases, in the order they happen. Rounds, Items and Charges share a rank: the health
# counter shows the round, then the box comes, then the counter boots up again for the charges.
const TABLE_PHASES := {"Door": 0, "Pills": 0, "PillsTaken": 0, "Revived": 0, "Hallway": 1, "Seat": 2, "WaiverOffered": 3, "Waiver": 4, "God": 4, "Rounds": 5, "Items": 5, "ItemsFull": 5, "Charges": 5, "Loading": 6, "Table": 7}
const HEAVEN_SCENE := "res://scenes/heaven.tscn"  # where DeathManager.MainDeathRoutine goes once the player's wire is cut
const SPLASH_SECONDS := 6.5     # the logo is gone by then; the game's own intro timer runs to 9
const LAST_ROUND := 2         # PlayerData.currentBatchIndex of the third and final round
const PLAYER_SLOTS := 8       # the player's item grid (ItemManager.GrabItem checks for 8)
# Once the match reaches one of these, only the phases listed may follow it at this table.
const MATCH_NEXT := {
	# Between a round won and the next round's box the game sets the new health with the camera
	# away from the counter: hold the win until the counter, the sweep of the items left on the
	# table, the box or the shells.
	"RoundWon": ["FinalRound", "Rounds", "ClearingTable", "Items", "ItemsFull", "God", "Charges", "Loading", "Table"],
	"FinalRound": ["Rounds", "ClearingTable", "Items", "ItemsFull", "God", "Charges", "Loading", "Table"],
	"Won": ["DoubleOrNothing", "CashOut", "Savor", "Ending"],
	"DoubleOrNothing": ["Won", "Rounds", "Items", "ItemsFull", "Charges", "Loading", "Table", "CashOut", "Savor", "Ending"],
	"CashOut": ["Savor", "Ending"],
	"Savor": ["Ending"],
	"Ending": [], "Lost": [], "Died": [],
}
var _phase := ""              # last phase sent: "Splash", "Menu", a TABLE_PHASES or match name, or "" (nothing known)
var _phase_round := 0         # the round (1-3) sent with it, or 0
var _clear_due := false       # a round was won with items on the table: the next round's handout clears them first
# Seconds until the next phase check.
var _phase_in := 0.0
var _phase_sent := ""         # the last phase line queued, to re-send it when what it carries changes
# What Steam answered for each achievement id, for as long as the game runs: one the player has is
# never asked about again (see _achieved).
var _steam_answers := {}
var _intro: Node              # IntroManager: the restroom and the two doors
var _pill_flicker_reset := -1  # the frame the pill bottle last stopped flickering (see _on_pill_choice_animation)
var _pills_taken := false     # "yes" to the pills, at this table
# The player has seen the backroom door in the intro.
var _saw_backroom_door := false
var _past_intro := false      # the shells have been out at this table
var _round := 0               # PlayerData.currentBatchIndex of the round being played
# ShellSpawner.sequenceArray as the dealer went down: shells left over from the round won, kept
# (not in play) until the next round's MainShellRoutine replaces the array.
var _spent_shells = null
# This load's box was out: the health counter now boots up for the charges, not the round.
var _after_box := false
var _box_full := false        # this box ran out of space with items still in it (see _items_phase)
var _saw_cash_lid := false    # the cash briefcase's lid could be opened
var _desk_since_load := false # the player has had a turn with the shells of the last load
# The value last sent per type, for the lines sent only when they change (see _send_if_changed):
# "picks" ("picked/of" while the item box is out, see _watch_picks), "name" (from the waiver
# machine, see _watch_name).
var _last_sent := {}


func _ready() -> void:
	process_mode = Node.PROCESS_MODE_ALWAYS  # keep the connection alive on the pause menu
	_check_scripts()  # at start-up, at the menu: the fields are checked once a table is found


func _process(delta: float) -> void:
	# Connect or retry, and read anything the advisor sent.
	_update_connection(delta)
	# Send the game's volume when it changes.
	_watch_volume(delta)
	# Find the game's nodes again after a scene change.
	_update_game_nodes(delta)
	if is_instance_valid(_rm):
		# At a table: watch the match.
		_observe(delta)
	# Send what's queued.
	_flush()


# =============================================================================================
# Connection: retry quietly every RETRY_SECONDS until the advisor is listening (more often at
# first, see QUICK_RETRY_SECONDS).
# =============================================================================================

func _update_connection(delta: float) -> void:
	_uptime += delta
	_peer.poll()
	var status := _peer.get_status()
	# Connected: on the first frame of a new connection, say hello and catch the advisor up.
	if status == StreamPeerTCP.STATUS_CONNECTED:
		if not _was_connected:
			_was_connected = true
			_ever_connected = true
			# Anything half-sent belonged to the old connection.
			_outbox.clear()
			# Reset first, so the new connection starts clean even if a line below fails.
			_last_state = {}        # resend the current table and turn too
			_last_sent = {}         # and the picks and the name on the waiver, if one is being typed
			_desk_visible = false
			_cheat = false          # a new connection starts fair; the advisor asks again
			_volume_sent = -1.0     # and is told the game's volume again
			_inbox = ""
			_queue(_hello())
			# Says how many lines are the load so far, re-sent: the advisor takes them in without
			# flashing or counting them again (it may have seen them before the connection dropped).
			if not _since_load.is_empty():
				_queue({"type": "replay", "count": _since_load.size()})
			# Then every line since the last load.
			for line in _since_load:
				_queue(line)
			if _phase != "":
				_phase_sent = _phase_line(true)
				_queue(_phase_sent)  # after the replay, so the walkthrough has the last word
			if not _missing.is_empty():
				_queue(_compat_line())  # every connection: the advisor may have started after the game
		_read_inbox()
		return
	# Still trying to connect.
	if status == StreamPeerTCP.STATUS_CONNECTING:
		_connecting_for += delta
		if not _quick_retry() or _connecting_for < QUICK_CONNECT_WAIT:
			return
		_retry_in = 0.0  # still pending: most likely hanging on a closed port, so try afresh now
	# Not connected (never was, refused, or the advisor closed).
	_was_connected = false
	_retry_in -= delta
	if _retry_in <= 0.0:
		_retry_in = QUICK_RETRY_SECONDS if _quick_retry() else RETRY_SECONDS
		_connecting_for = 0.0
		_peer.disconnect_from_host()
		_peer.connect_to_host(HOST, PORT)


# True while the game is just starting and the advisor hasn't answered yet (see QUICK_RETRY_SECONDS).
func _quick_retry() -> bool:
	return not _ever_connected and _uptime < QUICK_RETRY_FOR


# Reads what the advisor sent, without waiting. Only {"type":"cheat","on":true|false} means anything.
func _read_inbox() -> void:
	# Nothing waiting: done.
	var available := _peer.get_available_bytes()
	if available <= 0:
		return
	var result: Array = _peer.get_partial_data(available)
	if result[0] != OK:
		return
	_inbox += (result[1] as PackedByteArray).get_string_from_utf8()
	if _inbox.length() > MAX_INBOX:
		_inbox = ""  # not something the advisor sends; drop it
		return
	# Handle each complete line.
	while _inbox.contains("\n"):
		var at := _inbox.find("\n")
		var line := _inbox.substr(0, at)
		_inbox = _inbox.substr(at + 1)
		var message = JSON.parse_string(line)
		if message is Dictionary and message.get("type") == "cheat":
			_cheat = message.get("on") == true
			_cheat_order = null  # switched on: send the order at once (see _watch_cheat)


# The game's volume: its master audio bus (where the game's own volume setting goes), 0 while it
# is muted. Sent on connecting, whenever it changes, and every 10 seconds anyway, so the
# overlay's sounds come back even if a line was lost or the overlay restarted. Not replayed.
func _watch_volume(delta: float) -> void:
	# Only while connected.
	if not _was_connected:
		return
	_volume_in -= delta
	if _volume_in > 0.0 and _volume_sent >= 0.0:
		return
	_volume_in = VOLUME_SECONDS
	# The master bus's volume as 0..1, or 0 while muted.
	var level := 0.0
	if not AudioServer.is_bus_mute(0):
		level = clampf(db_to_linear(AudioServer.get_bus_volume_db(0)), 0.0, 1.0)
	level = snappedf(level, 0.01)
	_volume_resend_in -= VOLUME_SECONDS
	if level != _volume_sent or _volume_resend_in <= 0.0:
		_volume_sent = level
		_volume_resend_in = VOLUME_RESEND
		_queue({"type": "volume", "level": level})


# The first line on every connection: protocol version and whether this is a game we can read.
func _hello() -> Dictionary:
	return {"type": "hello", "version": PROTOCOL_VERSION, "mode": _mode if _mode != "" else "unsupported"}


# Sends a match message and keeps it for replay; a load starts the replay list over.
func _send(message: Dictionary) -> void:
	var line := JSON.stringify(message)
	if message.get("type") == "load":
		_since_load.clear()
	if _since_load.size() < MAX_REPLAY:
		_since_load.append(line)
	_queue(line)


# Adds a message (or a line already in JSON) to the outgoing bytes, only while connected.
func _queue(message) -> void:
	if not _was_connected:
		return
	var line: String = message if message is String else JSON.stringify(message)
	_outbox.append_array((line + "\n").to_utf8_buffer())
	if _outbox.size() > MAX_OUTBOX:
		_drop_connection()  # the advisor isn't reading; reconnecting replays what matters


# Sends as much as the socket takes right now, without ever waiting.
func _flush() -> void:
	if not _was_connected or _outbox.is_empty():
		return
	var result: Array = _peer.put_partial_data(_outbox)
	if result[0] != OK:
		_drop_connection()
		return
	# Keep whatever didn't fit for next frame.
	var sent: int = result[1]
	if sent > 0:
		_outbox = _outbox.slice(sent)


# Forget the connection and try again after the usual wait.
func _drop_connection() -> void:
	_outbox.clear()
	_was_connected = false
	_peer.disconnect_from_host()
	_retry_in = RETRY_SECONDS


# =============================================================================================
# Finding the game's managers. They live in the main scene, which is rebuilt after every death,
# so look again whenever the RoundManager we had is gone.
# =============================================================================================

func _update_game_nodes(delta: float) -> void:
	# Still have the table: nothing to find.
	if is_instance_valid(_rm):
		return
	_search_in -= delta
	if _search_in > 0.0:
		return
	# Look once a second.
	_search_in = 1.0

	var found := {}
	_scan(get_tree().root, found)
	var rm: Node = found.get("res://scripts/RoundManager.gd", [null])[0]
	var mode := "singleplayer" if rm != null else "unsupported"
	if mode != _mode:
		# Tell the advisor when the mode changes.
		_mode = mode
		_queue(_hello())
	if rm == null:
		# No table: the main menu, or a scene with nothing to say (death screen, multiplayer).
		# "Splash" while the menu plays its opening logo (MenuManager.viewing_intro, until
		# FinishIntro), then "Menu".
		var menu: Node = found.get("res://scripts/MenuManager.gd", [null])[0]
		if menu == null:
			# "Heaven" at the gates after a death in the last round, which last longer than the death screen.
			var scene := get_tree().current_scene
			_set_phase("Heaven" if scene != null and scene.scene_file_path == HEAVEN_SCENE else "")
		else:
			var shown = menu.get("t")  # seconds the intro has run (MenuManager.T); it ends itself at 9
			var splash: bool = menu.get("viewing_intro") == true and not (shown is float and shown >= SPLASH_SECONDS)
			_set_phase("Splash" if splash else "Menu")
		return

	# A table: remember its managers and start this table fresh.
	_rm = rm
	_intro = found.get("res://scripts/IntroManager.gd", [null])[0]
	_pill_flicker_reset = -1
	_pills_taken = false
	_saw_backroom_door = false
	_saw_cash_lid = false
	_desk_since_load = false
	_past_intro = false
	_spent_shells = null
	_box_full = false
	_since_load.clear()  # the last table's load is not this table's: don't replay it on a reconnect
	_phase = ""          # a new table: the walkthrough starts again (sent by _watch_phase)
	_clear_due = false
	_phase_round = 0
	_phase_in = 0.0
	_spawner = _node(rm.get("shellSpawner"))
	_items = _node(rm.get("itemManager"))
	_ai = _node(rm.get("dealerAI"))
	_interaction = _node(_dig(_items, ["interaction"]))
	var phone: Node = found.get("res://scripts/BurnerPhone.gd", [null])[0]
	_dialogue = _node(_dig(phone, ["dia"]))
	_examiners.assign(found.get("res://scripts/ShellExamine.gd", []))

	# Shots: the shotgun animation says who shoots whom, before the shell fires. The player's and
	# the dealer's scripts each hold a reference to it; connect to both in case they differ.
	for source in [_ai, found.get("res://scripts/ShotgunShooting.gd", [null])[0]]:
		_hook(_dig(source, ["animator_shotgun"]), _on_shotgun_animation)
	# The player's hands say which item the player is using (beer, magnifier, phone).
	_hook(_dig(_interaction, ["animator_playerHands"]), _on_player_hands_animation)

	# The pills: which answer the player gives.
	_hook(_dig(_intro, ["anim_pillflicker"]), _on_pill_flicker_animation)
	_hook(_dig(_intro, ["animator_pillchoice"]), _on_pill_choice_animation)

	# Check the game still has what we read, then take in the table as it stands.
	_check_fields()
	_shell_count = _sequence_size()
	_load_shells = _sequence()  # shells already in the gun when we arrive aren't a new load
	_read_table()
	_last_state = {}
	_desk_visible = false
	_pending_shot = {}
	_beer_by = ""
	_adrenaline_by = ""
	_medicine = {}


# Collects every node under node (itself included) into into, keyed by the path of the script it
# runs: script path -> [nodes], each list in depth-first order.
func _scan(node: Node, into: Dictionary) -> void:
	var script = node.get_script()
	if script != null:
		if not into.has(script.resource_path):
			into[script.resource_path] = []
		into[script.resource_path].append(node)
	for child in node.get_children():
		_scan(child, into)


# Calls handler whenever anim, if it is an AnimationPlayer, starts an animation (connected only once).
func _hook(anim, handler: Callable) -> void:
	if anim is AnimationPlayer and not anim.animation_started.is_connected(handler):
		anim.animation_started.connect(handler)


# The value if it's a live node, else null.
func _node(value) -> Node:
	return value if is_instance_valid(value) and value is Node else null


# =============================================================================================
# Watching the game, once per frame.
# =============================================================================================

func _observe(delta: float) -> void:
	# Each watcher looks at one thing and sends a line when it changes.
	_watch_shells()
	_watch_cheat()
	_watch_items(delta)
	_watch_reveals(delta)
	_watch_state()
	_watch_turn()
	_watch_phase(delta)
	_watch_name()
	_watch_picks()


func _on_shotgun_animation(anim_name: StringName) -> void:
	# Which shot animation started: remember who aims at whom and the target's HP, to tell live from blank.
	var who = SHOT_ANIMATIONS.get(String(anim_name))
	if who == null or not is_instance_valid(_rm):
		return
	_pending_shot = {
		"shooter": who[0], "target": who[1], "hp_before": _hp(who[1]),
		"damage": int(_rm.get("currentShotgunDamage")), "sent": false,
	}
	_medicine_done()  # whatever the medicine did, it's done before anyone shoots
	# The player has the gun on themselves, about two seconds before it fires (ShotgunShooting.Shoot).
	# Like the phase it is not part of the load replay: after a reconnect that moment is gone.
	if who == ["Player", "Player"]:
		_queue({"type": "aim", "target": "Player"})


# The answer to the pills (IntroManager.SelectedPill): both answers put the choice away ("hide"), but
# only a yes stops the bottle's flicker in the same call, just before. Picking the bottle up stops it
# too, seconds earlier. Sent at once, before the screen goes dark.
func _on_pill_flicker_animation(anim_name: StringName) -> void:
	if String(anim_name) == "RESET":
		_pill_flicker_reset = Engine.get_process_frames()


func _on_pill_choice_animation(anim_name: StringName) -> void:
	if String(anim_name) == "hide" and _pill_flicker_reset == Engine.get_process_frames():
		_pills_taken = true
		_phase_in = 0.0  # don't wait for the next look


# The player's hands: note what they're about to use, and how long to watch for its result.
func _on_player_hands_animation(anim_name: StringName) -> void:
	match String(anim_name):
		"player use beer":
			_beer_by = "Player"
		"player use magnifier":
			# Watch for the magnifier's shell for up to 10 seconds.
			_await_magnifier = 10.0
		"player use burner phone":
			# Watch for the phone's message for up to 12 seconds.
			_await_phone = 12.0
			_build_phone_texts()


# --- shells -----------------------------------------------------------------------------------

func _watch_shells() -> void:
	# A live shot shows on the health counter before the shell leaves the gun, and a killing shot
	# may end the game before it leaves at all, so report it as soon as the HP drops.
	if not _pending_shot.is_empty() and not _pending_shot["sent"] \
			and _hp(_pending_shot["target"]) < _pending_shot["hp_before"]:
		_watch_state()  # the new HP first, so the advisor knows whether anyone is left to take a turn
		_send_shot(true)

	# A new load: a new shell array with shells in it. The game empties the gun first (a new, empty
	# array at the start of ShellSpawner.MainShellRoutine), but a round won with shells left keeps
	# them until then, so the count alone could miss a load of no more shells than were left.
	# A count that grows covers a game that refills the same array instead.
	var sequence = _sequence()
	var count := _sequence_size()
	var new_array: bool = count > 0 and not is_same(sequence, _load_shells)
	if new_array or count > _shell_count:
		_load_shells = sequence
		_send_load()
	elif count == _shell_count - 1:
		# One shell fewer: a shot or a beer.
		_shell_left()
	_shell_count = count


# Cheat mode only: the real shells in the gun, chambered first, whenever they change (a load, a
# shell leaving, an inverter flipping the chambered one). Queued straight to the advisor and kept
# out of the reconnect replay, so a fair connection never gets an old order.
func _watch_cheat() -> void:
	if not _cheat or not _was_connected:
		return
	var sequence = _sequence()
	if not (sequence is Array) or not _shells_in_play():
		_cheat_order = null  # the next load is sent even if it happens to match the last one
		return
	# The order as "Live"/"Blank" words, chambered first.
	var order: Array = []
	for shell in sequence:
		order.append("Live" if str(shell).to_lower() == "live" else "Blank")
	if order == _cheat_order:
		return
	_cheat_order = order
	_queue({"type": "shells", "order": order})


func _send_load() -> void:
	# The round being played (RoundClass): the counts the game announces at load.
	var current = _current_round()
	if current == null:
		return
	_check_round(current)
	_read_table()
	_pending_shot = {}
	_beer_by = ""
	_desk_since_load = false
	# The load starts the advisor from a clean slate (KnowledgeTracker.Load), which knows nothing of
	# cuffs or a sawn-off barrel carried over from the last load: send the whole table again right
	# after it (_observe runs _watch_state after _watch_shells, in this same frame).
	_last_state = {}
	var message := {
		"type": "load", "live": int(current.get("amountLive")), "blank": int(current.get("amountBlank")),
		"itemsPerBox": _box_allowance(),  # this load's box, which the next load repeats
		"loadIndex": int(_rm.get("currentRound")),  # which load of the round this is, from 0
	}
	message.merge(_hp_and_items())
	_send(message)


# A shell left the gun: settle a pending shot, or report a beer's ejected shell.
func _shell_left() -> void:
	if not _pending_shot.is_empty():
		if not _pending_shot["sent"]:
			_send_shot(false)  # the HP never dropped: it was a blank
		_pending_shot = {}
		return
	if _beer_by == "":
		return  # not a shot or a beer: the game clearing the gun for the next round

	# A beer racked it out. The ejected shell is drawn in its colour.
	var manager := _node(_dig(_interaction, ["shellEject_player"]) if _beer_by == "Player" else _dig(_ai, ["shellEject_dealer"]))
	_send({"type": "eject", "by": _beer_by, "result": _shell_colour(manager)})
	_beer_by = ""


# Reports the pending shot, live or blank.
func _send_shot(live: bool) -> void:
	_pending_shot["sent"] = true
	_send({
		"type": "shot", "shooter": _pending_shot["shooter"], "target": _pending_shot["target"],
		"result": "Live" if live else "Blank", "damage": _pending_shot["damage"] if live else 0,
	})


# "Live" or "Blank" by which material source's shell mesh is drawn with (source.mesh compared
# against source.mat_live and mat_blank), or null. source is a beer's eject node or a ShellExamine.
func _shell_colour(source):
	var mesh = _dig(source, ["mesh"])
	if not (mesh is MeshInstance3D):
		return null
	var shown = mesh.get_surface_override_material(1)
	if shown != null and shown == source.get("mat_live"):
		return "Live"
	if shown != null and shown == source.get("mat_blank"):
		return "Blank"
	return null


# --- items ------------------------------------------------------------------------------------

func _watch_items(delta: float) -> void:
	# Used items are freed by the game (queue_free). Items that merely moved off the table, as when
	# it is cleared between batches, are still valid nodes and don't count as used.
	# Anything gone from the table since last frame was used.
	for holder in _on_table:
		if not is_instance_valid(holder) or holder.is_queued_for_deletion():
			_item_used(_on_table[holder][0], _on_table[holder][1])
	_read_table()

	# Adrenaline: if nothing gets stolen in time, report it on its own.
	if _adrenaline_by != "":
		_adrenaline_wait -= delta
		var stealing: bool = is_instance_valid(_interaction) and bool(_interaction.get("stealing"))
		if _adrenaline_wait <= 0.0 and not stealing:  # took nothing (the steal timer ran out)
			_send({"type": "item", "by": _adrenaline_by, "item": "Adrenaline"})
			_adrenaline_by = ""
	# Medicine: report once the HP moves, or when the wait runs out.
	if not _medicine.is_empty():
		_medicine["wait"] -= delta
		if _hp(_medicine["message"]["by"]) != _medicine["hp_before"] or _medicine["wait"] <= 0.0:
			_medicine_done()


# An item left the table: report it (adrenaline and medicine wait a bit to see what follows).
func _item_used(side: String, item: String) -> void:
	if item == "Adrenaline":
		_adrenaline_by = side  # reported together with whatever gets stolen
		_adrenaline_wait = 8.0 if side == "Player" else 12.0
		return
	var by := side
	var message := {"type": "item", "by": side, "item": item}
	if _adrenaline_by != "" and side != _adrenaline_by:
		by = _adrenaline_by  # an item left the OTHER side: it was stolen and used
		message = {"type": "item", "by": by, "item": "Adrenaline", "stolen": item}
		_adrenaline_by = ""
	if item == "ExpiredMedicine":
		_medicine = {"message": message, "hp_before": _hp(by), "wait": 9.0}  # report once HP moves
		return
	if item == "Beer" and by == "Dealer":
		_beer_by = "Dealer"
	_send(message)
	if item == "Inverter":
		_send({"type": "invert", "by": by})


# Sends the held medicine message, with Healed or Hurt if the HP changed.
func _medicine_done() -> void:
	if _medicine.is_empty():
		return
	var message: Dictionary = _medicine["message"]
	var hp := _hp(message["by"])
	if hp != _medicine["hp_before"]:
		message["medicine"] = "Healed" if hp > _medicine["hp_before"] else "Hurt"
	_send(message)
	_medicine = {}


# Items on the table. Each is a child of ItemManager.itemSpawnParent whose second child is an
# InteractionBranch with itemName and isPlayerSide. Fills _on_table and _inventory.
func _read_table() -> void:
	_on_table = {}
	_inventory = {"Player": {}, "Dealer": {}}
	_trays = {"Player": [], "Dealer": []}
	var parent = _dig(_items, ["itemSpawnParent"])
	if not (parent is Node):
		return
	var in_hand = _items.get("activeItem")  # an item the player is still carrying from the briefcase
	for holder in parent.get_children():
		if holder.is_queued_for_deletion() or holder.get_child_count() < 2:
			continue
		# The item's InteractionBranch: its name and side.
		var branch = holder.get_child(1)
		var item = ITEM_NAMES.get(str(branch.get("itemName")))
		if item == null:
			continue
		# Skip a dealer item the player is carrying from the briefcase.
		var players := bool(branch.get("isPlayerSide"))
		if not players and is_instance_valid(in_hand) and holder == in_hand:
			continue
		var side := "Player" if players else "Dealer"
		_on_table[holder] = [side, item]
		_inventory[side][item] = _inventory[side].get(item, 0) + 1
		_trays[side].append(item)


# --- the player's own reveals ------------------------------------------------------------------

func _watch_reveals(delta: float) -> void:
	# The magnifier: the first examiner showing a coloured shell has the answer.
	if _await_magnifier > 0.0:
		_await_magnifier -= delta
		for examiner in _examiners:
			# ShellExamine shows the chambered shell in the player's hand, coloured live or blank.
			var shell_parent = _dig(examiner, ["shellParent"])
			var colour = _shell_colour(examiner) if is_instance_valid(shell_parent) and shell_parent is Node3D and shell_parent.visible else null
			if colour != null:
				_send({"type": "reveal", "position": 0, "shell": colour, "source": "MagnifyingGlass"})
				_await_magnifier = 0.0
				break
	# The phone: its message on screen, matched against every message it could show.
	if _await_phone > 0.0:
		_await_phone -= delta
		var label = _dig(_dialogue, ["dialogueUI"])
		if label is Label and label.visible and _phone_texts.has(label.text):
			var found: Array = _phone_texts[label.text]
			_send({"type": "reveal", "position": found[0], "shell": found[1], "source": "BurnerPhone"})
			_await_phone = 0.0


# The burner phone puts "<Nth shell>\n... <live/blank>" on screen (BurnerPhone.SendDialogue).
# Build every message it could show, the same way the game does (so any language works).
func _build_phone_texts() -> void:
	_phone_texts = {}
	for position in range(1, 7):  # SEQUENCE2..SEQUENCE7 = the 2nd..7th shell
		var which := tr(tr("SEQUENCE%d" % (position + 1)))
		_phone_texts[which + "\n... " + tr(tr("LIVEROUND") % "")] = [position, "Live"]
		_phone_texts[which + "\n... " + tr(tr("BLANKROUND") % "")] = [position, "Blank"]


# --- table state and turn -----------------------------------------------------------------------

# Sends the table (HP, items, cuffs, saw) whenever any of it changes.
func _watch_state() -> void:
	var state := _state_message()
	if state != _last_state:
		_last_state = state
		_send(state)


func _state_message() -> Dictionary:
	# The game keeps "cuffed" true during the skipped turn too; the advisor wants "will skip next turn".
	var player_cuffed := bool(_rm.get("playerCuffed")) and not bool(_rm.get("playerAboutToBreakFree"))
	var dealer_cuffed := bool(_rm.get("dealerCuffed")) and not (is_instance_valid(_ai) and bool(_ai.get("dealerAboutToBreakFree")))
	var state := {
		"type": "state", "playerCuffed": player_cuffed, "dealerCuffed": dealer_cuffed,
		"playerCuffsOn": bool(_rm.get("playerCuffed")), "dealerCuffsOn": bool(_rm.get("dealerCuffed")),
		"sawActive": bool(_rm.get("barrelSawedOff")),
		# Double or nothing: its dealer shoots by the shell counts instead of a coin flip.
		"doubleOrNothing": _rm.get("endless") == true,
		# The final round of a normal match: at 2 HP or less a side's wire is cut and it can't heal.
		"suddenDeath": _batch_index() == LAST_ROUND and _rm.get("endless") != true,
		# The last round of a double or nothing run: doubling again leaves the items on the table
		# (RoundManager.EndMainBatch returns before it sets ItemManager.newBatchHasBegun).
		"itemsCarryOver": _batch_index() == LAST_ROUND and _rm.get("endless") == true,
	}
	state.merge(_hp_and_items())
	return state


# Both sides' HP and items, in the load and state lines (JSON.stringify sorts the keys, so where
# they are merged in doesn't change the line).
func _hp_and_items() -> Dictionary:
	return {
		"playerHp": _hp("Player"), "dealerHp": _hp("Dealer"), "maxHp": _max_hp(),
		"playerItems": _inventory.get("Player", {}), "dealerItems": _inventory.get("Dealer", {}),
		"playerTray": _trays["Player"], "dealerTray": _trays["Dealer"],
	}


# The game shows the shotgun button (RoundManager.SetupDeskUI) whenever the player may act:
# at the start of their turn and again after each item they use.
func _watch_turn() -> void:
	var desk = _rm.get("deskUI_shotgun")
	# is_visible_in_tree, not .visible: the button keeps visible = true while its parent panel is
	# hidden, so only this tells us it is really on screen.
	var visible: bool = is_instance_valid(desk) and desk is CanvasItem and desk.is_visible_in_tree()
	# A turn starts when the button appears.
	if visible and not _desk_visible:
		var turn := {"type": "turn", "side": "Player"}
		# How many items the game counts as used this turn (it starts over at 0 with a new turn),
		# for the achievements earned with the shotgun. Left out if the game has no such list.
		var used = _rm.get("playerCurrentTurnItemArray")
		if used is Array:
			turn["usedThisTurn"] = used.size()
		# What Steam says now about the achievements earned with the shotgun, so this turn's advice
		# has them (the phase line may come later, and a shot may have just earned one).
		var achieved := _achieved(_turn_achievements(), true)
		if not achieved.is_empty():
			turn["achieved"] = achieved
		_send(turn)
	_desk_visible = visible
	if visible:
		_desk_since_load = true


# --- the intro, step by step -------------------------------------------------------------------
# Where the player is before the first load, read from what the game's own scripts switch on:
#   Door     the restroom (IntroManager), until the backroom door has been used
#   Pills    instead of Door while double or nothing's pills can still be taken (see _pills_offered)
#   PillsTaken  from the yes to the pills until the game has taken them, about two seconds later while
#            the screen is dark (RoundManager.endless); then Door
#   Hallway  through the bathroom door (IntroManager.animator_camera "camera exit bathroom"), the
#            club's music opening up, until the backroom door is used
#   Seat     IntroManager.intbranch_backroomdoor was clickable and no longer is: walking in to the
#            table, the dealer arriving
#   WaiverOffered  Signature (RoundManager.sign) offers the waiver on the table (intrbranch_waiver
#            clickable): it has to be picked up first
#   Waiver   the waiver is picked up: the name machine shows (btnParent_signature /
#            parent_signatureMachineMainParent)
#   God      the same, while the letters typed spell GOD (the game refuses it, with an achievement)
#   Rounds   the round is being set up (RoundManager.lerping, or the waiver just signed): the camera
#            is on the health counter (RoundManager.RoundIndicator, HealthCounter.Bootup); it holds
#            until the box or the shells (see _setup_phase)
#   Items    the item briefcase is out (CompartmentManager "show briefcase"); ItemsFull while the
#            player's slots are all taken (see _items_phase)
#   Charges  the counter boots up again after the box, until the shells (see _setup_phase)
#   Loading  the shells shown are put away (ShellSpawner "hide shells") and the dealer loads them
#            (ShellLoader.LoadShells), until the shotgun is back on the table (see _shells_phase)
#   Table    the player's first turn with those shells (RoundManager.SetupDeskUI): the advice
#   Revived  instead of Door after dying in round 1 or 2 (PlayerData.playerEnteringFromDeath, the
#            same flag IntroManager uses to play the defibrillator revival), with the round number
# Intro phases only move forward at one table (a new table starts over), so a step that briefly
# looks like an earlier one never sends the player back.
#
# Once the shells have been out, the match (see _match_phase) goes back and forth instead: round 2
# loads after round 1 is won. "Round" is what the game shows on its round indicator
# (PlayerData.currentBatchIndex + 1); the game's own "rounds" are our loads.

func _watch_phase(delta: float) -> void:
	# The backroom door and the cash lid are checked every frame, so a quick click is never missed.
	var door_open := _backroom_door_open()
	if door_open:
		_saw_backroom_door = true  # only IntroManager.Interaction_BackroomDoor turns it off again
	if _cash_lid_open():
		_saw_cash_lid = true       # only BriefcaseMachine.OpenLid turns it off again
	# The rest only every PHASE_SECONDS.
	_phase_in -= delta
	if _phase_in > 0.0:
		return
	_phase_in = PHASE_SECONDS
	# The phase line itself (re-sent when what it carries changes).
	_watch_phase_line()
	# In the match: phases may go back and forth, as MATCH_NEXT allows.
	if _past_intro:
		var phase := _match_phase()
		var allowed = MATCH_NEXT.get(_phase)
		if phase != "" and (allowed == null or phase in allowed):
			var number := 0
			if phase == "RoundWon" or phase == "Died":
				number = _round + 1
			_set_phase(phase, number)
		return
	# In the intro: only ever forward (see TABLE_PHASES).
	var detected := _table_phase(_saw_backroom_door and not door_open)
	var rank: int = TABLE_PHASES.get(detected, -1)
	var current: int = TABLE_PHASES.get(_phase, -1)
	# GOD from the item box ranks with the waiver's, below the box: let it through from the box.
	var from_box: bool = detected == "God" and _phase in ["Items", "ItemsFull"]
	if detected != "" and (rank >= current or from_box):
		if detected == "Table":
			_past_intro = true
			_round = _batch_index()
		_set_phase(detected, _batch_index() + 1 if detected == "Revived" else 0)


# Which intro step the player is at, latest step first.
func _table_phase(through_backroom_door: bool) -> String:
	if _sequence_size() > 0:
		return _shells_phase()
	if _rm.get("lerping") == true or _camera_socket() == "health counter" \
			or ((_phase == "Waiver" or _phase == "God") and _waiver_signed()):
		return _setup_phase()
	if _waiver_picked_up(through_backroom_door):
		return "God" if _typed_name() == "god" else "Waiver"
	if _waiver_offered(through_backroom_door):
		return "WaiverOffered"
	if through_backroom_door:
		return "Seat"
	if _in_hallway():
		return "Hallway"
	if _revived():
		return "Revived"
	if _pills_offered():
		return "PillsTaken" if _pills_taken else "Pills"
	return "Door"


# After the intro, checked in this order:
#   Died / Lost      health_player is 0. Lost when DeathManager.MainDeathRoutine ends the match: the
#                    player's wire is cut (RoundManager.wireIsCut_player) or in double or nothing
#   RoundWon / Won   health_opponent is 0; Won in the last round. It stays 0 through everything
#                    after the last round, so only then look for:
#     Savor / Ending   BriefcaseMachine.intbranch_lid was clickable and no longer is (OpenLid: the
#                      camera pans to the cash); Ending once EndingManager shows label_congrats
#     CashOut          the cash briefcase's latches or lid are clickable (BriefcaseMachine.MainRoutine)
#     DoubleOrNothing  RoundManager.intbranch_yes is clickable (BeginScoreLerp until Response)
#   Loading / Table  shells in the gun, both alive, as in the intro. Not the shells left over from a
#                    round won: they stay in ShellSpawner.sequenceArray through the next box
#   FinalRound       between loads of the last round, before the defibrillator cutter is set up
#                    (RoundManager.defibCutterReady), not in double or nothing (RoundManager.endless)
#   ClearingTable    after a round won with items left on the table, while the next round's
#                    handout sweeps them off (see _table_clearing)
#   Items / Charges  as in the intro; Reload when the gun runs dry mid-round
func _match_phase() -> String:
	if _hp("Player") <= 0:
		return "Lost" if _rm.get("wireIsCut_player") == true or _rm.get("endless") == true else "Died"
	if _hp("Dealer") <= 0:
		_spent_shells = _sequence()
		# "Yes" to double or nothing starts over at round 1 at once; "no" leaves the index alone.
		if _phase in ["DoubleOrNothing", "Rounds"] and _batch_index() == 0:
			return "Rounds"
		if _round < LAST_ROUND:
			if not _on_table.is_empty():
				_clear_due = true  # either side's items: the game clears them all
			return "RoundWon"
		if _saw_cash_lid and not _cash_lid_open():
			return "Ending" if _congrats_shown() else "Savor"
		if _cash_lid_open() or _allowed(_dig(_rm, ["brief", "intbranch_L"])) \
				or _allowed(_dig(_rm, ["brief", "intbranch_R"])):
			return "CashOut"
		if _allowed(_rm.get("intbranch_yes")):
			return "DoubleOrNothing"
		return "Won"
	# Only while both are alive: after a win the game moves on to the next round before the new
	# health is set, and the round just won must keep its number. The new health comes before the
	# next box (RoundManager.MainBatchSetup), the new shells after it.
	_round = _batch_index()
	if _shells_in_play():
		return _shells_phase()
	if _round == LAST_ROUND and _rm.get("endless") != true and _rm.get("defibCutterReady") != true:
		return "FinalRound"
	return _setup_phase()


# Before the shells, in the intro and between loads: "ClearingTable" while the last round's items are
# swept off, "Items" / "God" while the box is out, "Rounds" while the camera is on the health counter,
# then (or right after the waiver) held until the box or the shells. "Reload" when the gun ran dry
# mid-round; "" for no change.
func _setup_phase() -> String:
	if _table_clearing():
		return "ClearingTable"
	if _briefcase_out():
		_clear_due = false
		_after_box = true
		return _items_phase()
	_box_full = false  # the next box starts with nothing refused
	if _past_intro and _phase in ["Table", "Reload"]:
		return "Reload"  # first, as a last live shot also shows on the health counter
	var counter: bool = _camera_socket() == "health counter"
	if counter and _after_box:
		return "Charges"  # ShellSpawner.MainShellRoutine boots the counter after the box
	if counter or (not _past_intro and _phase in ["Waiver", "God"]):
		return "Rounds"
	return ""


# With shells in play: "Loading" once the shells shown are put away (ShellSpawner.anim_compartment
# "hide shells", then ShellLoader.LoadShells), "Table" from the player's first turn with them
# (ShellLoader ends in RoundManager.SetupDeskUI), "" while they are still on show.
func _shells_phase() -> String:
	_clear_due = false
	_after_box = false
	_box_full = false
	if _desk_since_load:
		return "Table"
	var anim = _dig(_spawner, ["anim_compartment"])
	if anim is AnimationPlayer and anim.assigned_animation == "hide shells":
		return "Loading"
	return ""


# The items left from the round won being swept off the table, at the start of the next round's
# handout: ItemManager.BeginItemGrabbing turns RoundManager.ignoring off, and while
# newBatchHasBegun is still on (set by RoundManager.EndMainBatch) it plays the "clear items"
# animation, then turns it off. Only after a round won with items on the table (_clear_due): the
# game's own requestingItemClear is never reset, so it would claim a clear for an empty table too.
# Never after the last round: EndMainBatch ends the game there instead.
func _table_clearing() -> bool:
	if not _clear_due:
		return false
	if _dig(_items, ["newBatchHasBegun"]) != true:
		if _phase == "ClearingTable":
			_clear_due = false  # swept: the box comes next
		return false
	return _rm.get("ignoring") == false


# CameraManager.activeSocket: where RoundManager last sent the camera (BeginLerp), or "".
func _camera_socket() -> String:
	var socket = _dig(_rm, ["camera", "activeSocket"])
	return socket if socket is String else ""


# EndingManager.label_congrats: the congratulations screen after the zoom on the cash.
func _congrats_shown() -> bool:
	return _shown(_dig(_rm, ["brief", "ending", "label_congrats"]))


# "Items", or "God" while the rare form from the item box is in the player's hands
# (ItemManager.GrabSpook plays speaker_god for those few seconds), or "ItemsFull" once all the
# player's slots are taken while the box still has items for them (ItemManager.numberOfOccupiedGrids
# == 8: GrabItem puts the next item back, says "NO SPACE" and ends the handout). A last pick that
# fills the eighth slot leaves nothing in the box, so that box stays "Items". Once full, a box stays
# full until it is put away, even if the refused grab is counted as a pick.
func _items_phase() -> String:
	var god = _dig(_items, ["speaker_god"])
	if god is AudioStreamPlayer2D and god.playing:
		return "God"
	var used = _dig(_items, ["numberOfOccupiedGrids"])
	if used is int and used >= PLAYER_SLOTS and (_box_full or _picks_left()):
		_box_full = true
		return "ItemsFull"
	return "Items"


# The box still has items for the player: fewer taken (ItemManager.numberOfItemsGrabbed) than the
# round hands out (RoundClass.numberOfItemsToGrab). True when the game doesn't say.
func _picks_left() -> bool:
	var allowed := _box_allowance()
	var picked = _dig(_items, ["numberOfItemsGrabbed"])
	return allowed <= 0 or not (picked is int) or picked < allowed


# How many items the round hands out from the box (RoundClass.numberOfItemsToGrab), or 0 if unknown.
func _box_allowance() -> int:
	var allowed = _dig(_current_round(), ["numberOfItemsToGrab"])
	return allowed if allowed is int else 0


# The cash briefcase's lid can be opened.
func _cash_lid_open() -> bool:
	return _allowed(_dig(_rm, ["brief", "intbranch_lid"]))


# Which round of three (0-2) the game is on.
func _batch_index() -> int:
	var index = _dig(_rm, ["playerData", "currentBatchIndex"])
	return index if index is int else 0


# Came back to the table after dying in round 1 or 2.
func _revived() -> bool:
	return _dig(_rm, ["playerData", "playerEnteringFromDeath"]) == true \
		and _dig(_rm, ["playerData", "enteringFromTrueDeath"]) != true


# Double or nothing is unlocked (IntroManager.allowingPills: the save's pills file exists, not after
# a death), not taken yet (RoundManager.endless, set by Endless.SetupEndless), and the player is
# still in the restroom (the camera hasn't left it through the bathroom door).
func _pills_offered() -> bool:
	if not is_instance_valid(_intro) or _intro.get("allowingPills") != true or _rm.get("endless") == true:
		return false
	var camera = _intro.get("animator_camera")
	return camera is AnimationPlayer and camera.assigned_animation != "camera exit bathroom"


# Out of the restroom: IntroManager.Interaction_BathroomDoor plays "camera exit bathroom" and the
# camera stays there until Interaction_BackroomDoor plays "camera enter backroom".
func _in_hallway() -> bool:
	var camera = _dig(_intro, ["animator_camera"])
	return camera is AnimationPlayer and camera.assigned_animation == "camera exit bathroom"


# The backroom door can be clicked.
func _backroom_door_open() -> bool:
	return _allowed(_dig(_intro, ["intbranch_backroomdoor"]))


# The waiver is picked up: the name machine is on screen.
func _waiver_picked_up(through_backroom_door: bool) -> bool:
	return through_backroom_door and (_shown(_dig(_rm, ["sign", "btnParent_signature"])) \
		or _shown(_dig(_rm, ["sign", "parent_signatureMachineMainParent"])))


# The waiver lies on the table and can be clicked to pick it up. Like _waiver_picked_up, only once
# the player is past the backroom door, in case the scene leaves any of the waiver's parts on.
func _waiver_offered(through_backroom_door: bool) -> bool:
	return through_backroom_door and _allowed(_dig(_rm, ["sign", "intrbranch_waiver"]))


# The name on the waiver machine so far (SignatureManager.letterArray), lower case.
func _typed_name() -> String:
	var letters = _dig(_rm, ["sign", "letterArray"])
	if not (letters is Array):
		return ""
	var typed := ""
	for letter in letters:
		if is_instance_valid(letter) and letter is Label3D:
			typed += letter.text
	return typed.to_lower()


# The name on the waiver machine as the player types it (SignatureManager.letterArray, up to six
# letters), sent whenever it changes while the machine is up: {"type":"name","name":"ab"}, then ""
# once it is put away. Like the phase it is not part of the load replay; after a reconnect it is
# sent again (see _update_connection).
func _watch_name() -> void:
	# The name, only while the machine is up.
	var shown := _shown(_dig(_rm, ["sign", "parent_signatureMachineMainParent"]))
	_send_if_changed("name", _typed_name() if shown else "")


# How many items the player has taken from the box out of how many the round allows
# (ItemManager.numberOfItemsGrabbed, RoundClass.numberOfItemsToGrab): {"type":"picks","picks":"1/4"},
# then "" once the box is put away.
func _watch_picks() -> void:
	var picks := ""
	# Only while the box is out, and only once the game says how many items it hands out.
	if _briefcase_out():
		var allowed := _box_allowance()
		var picked = _items.get("numberOfItemsGrabbed")
		if allowed > 0 and picked is int:
			picks = "%d/%d" % [mini(picked, allowed), allowed]
	_send_if_changed("picks", picks)


# Queues {"type": type, type: value} when value differs from the last one sent for type ("" at
# first and on every new connection).
func _send_if_changed(type: String, value: String) -> void:
	if value == _last_sent.get(type, ""):
		return
	_last_sent[type] = value
	_queue({"type": type, type: value})


# The player has signed the waiver (PlayerData.hasSignedWaiver).
func _waiver_signed() -> bool:
	return _dig(_rm, ["playerData", "hasSignedWaiver"]) == true


# The item briefcase is out on the table.
func _briefcase_out() -> bool:
	var anim = _dig(_items, ["comp", "animator_briefcase"])
	return is_instance_valid(anim) and anim is AnimationPlayer and anim.assigned_animation == "show briefcase"


# Remembers the phase and sends it, unless nothing changed.
func _set_phase(phase: String, number: int = 0) -> void:
	if phase == _phase and number == _phase_round:
		return
	_phase = phase
	_phase_round = number
	if phase != "" and _was_connected:
		_phase_sent = _phase_line(true)
		_queue(_phase_sent)  # not part of the load replay: on reconnect only the latest is sent


# While the phase stays, what its line carries can still change: an achievement unlocks right there
# (a minute in the club, GOD entered on the waiver). Then the line is sent again. Steam is asked
# again only about those still missing on the phases in ASK_AGAIN_ON, and about any it hasn't
# answered for yet; everywhere else a new phase or turn is when it is asked again.
func _watch_phase_line() -> void:
	if _phase == "" or not _was_connected or not ACHIEVEMENTS.has(_phase):
		return
	var line := _phase_line(_phase in ASK_AGAIN_ON)
	if line != _phase_sent:
		_phase_sent = line
		_queue(line)


# {"type":"phase","phase":"RoundWon","round":1}; "round" only when the phase has one.
# The phases in ACHIEVEMENTS also carry which of their achievements the player has ("achieved").
# DoubleOrNothing also carries what cashing out now would pay and whether it has been doubled yet
# (see _cash_out_fields).
func _phase_line(ask_again := false) -> String:
	var message := {"type": "phase", "phase": _phase}
	if _phase_round > 0:
		message["round"] = _phase_round
	# The round manager is freed when the player leaves for the menu, a moment before _phase catches up.
	var at_table := is_instance_valid(_rm)
	if _phase == "DoubleOrNothing" and at_table:
		message.merge(_cash_out_fields())
	var ids: Array
	if _phase == "Table":
		ids = _turn_achievements() if at_table else []
	else:
		ids = ACHIEVEMENTS.get(_phase, [])
	var achieved := _achieved(ids, ask_again)
	if not achieved.is_empty():
		message["achieved"] = achieved
	return JSON.stringify(message)


# The game's Steam achievement ids (AchievementManager.UnlockAchievement) the advisor can point out
# at each phase, and where the game unlocks them:
#   ach16  the leaderboard showing at least one score (Door, Pills)
#   ach3   IntroManager.SelectedPill: the double or nothing pills taken
#   ach14  IntroManager.CountTimer: over 60 s between the bathroom door and the backroom door
#   ach11  SignatureManager.Input_Enter: GOD typed on the waiver
#   ach1   EndingManager.BeginEnding: cashed out, at the end of any run
#   ach5   EndingManager.BeginEnding: cashed out of double or nothing without doubling
#   ach6   the same, after doubling at least once
#   ach7   the same, with RoundManager.endscore over 1,000,000
#   ach10  DeathManager.MainDeathRoutine: died in double or nothing with endscore over 1,000,000
# and on the player's turns (Table), keyed on RoundManager.playerCurrentTurnItemArray:
#   ach2   Heaven._ready: died for good, in the last round of a normal match
#   ach8   ShotgunShooting: a blank at yourself with as many live as blank, no magnifying glass or
#          burner phone this turn
#   ach12  all 9 kinds of item used in one turn
#   ach13  a live at yourself, the magnifying glass used this turn
#   ach15  a live at yourself, the handsaw used this turn
const ACHIEVEMENTS := {
	"Door": ["ach16"],
	"Pills": ["ach3", "ach16"],
	"Hallway": ["ach14"],
	"Waiver": ["ach11"],
	"DoubleOrNothing": ["ach1", "ach5", "ach6", "ach7", "ach10"],
	"Table": ["ach2", "ach8", "ach12", "ach13", "ach15"],
}
# The phases whose achievement can unlock while the phase stays on screen (see _watch_phase_line):
# High Rollers by looking at the leaderboard (Door, Pills), the club minute, GOD on the waiver.
const ASK_AGAIN_ON := ["Door", "Pills", "Hallway", "Waiver"]

# The table's achievements the advisor could hint at on this turn, by what is on the table (a superset
# of Achievements.TurnNote's conditions): Steam isn't asked about the rest.
func _turn_achievements() -> Array:
	var ids := []
	var endless: bool = _rm.get("endless") == true
	# Bronze Gates: the last round of a normal match.
	if _batch_index() == LAST_ROUND and not endless:
		ids.append("ach2")
	# Coin Flip: always asked. Asking only when the shells left are half live would tell the advisor
	# something about the hidden order (after an inverter the real counts aren't the public ones).
	ids.append("ach8")
	# The kinds of item the player holds or has used this turn. A used item the bridge can't name
	# could be any of them: then ask about all of them.
	var kinds := {}
	for item in _inventory.get("Player", {}):
		kinds[item] = true
	var used = _rm.get("playerCurrentTurnItemArray")
	var unsure := not (used is Array)
	if used is Array:
		for entry in used:
			var item = ITEM_NAMES.get(str(entry).to_lower())
			if item == null:
				unsure = true
			else:
				kinds[item] = true
	# Why? and Going Out With Style!: the magnifying glass or the handsaw. Full House: 7 kinds or more.
	if unsure or kinds.has("MagnifyingGlass"):
		ids.append("ach13")
	if unsure or kinds.has("Handsaw"):
		ids.append("ach15")
	if unsure or kinds.size() >= 7:
		ids.append("ach12")
	return ids


# {"ach3": false, ...}: only the ones Steam answered for. The game's GodotSteam singleton has
# getAchievement, a read the game itself never makes. Without Steam (or not signed in, or before it
# has the player's stats) its "ret" is false: left out, and asked again next time.
# An answer is remembered: one the player has is never asked again, one they lack only when
# ask_again (they may have just earned it).
func _achieved(ids: Array, ask_again := false) -> Dictionary:
	var achieved := {}
	var steam = Engine.get_singleton("Steam") if Engine.has_singleton("Steam") else null
	for id in ids:
		var known = _steam_answers.get(id)
		if known == true or (known == false and not ask_again) or steam == null:
			if known != null:
				achieved[id] = known
			continue
		if not is_instance_valid(steam) or not steam.has_method("getAchievement"):
			continue
		var result = steam.getAchievement(id)
		if result is Dictionary and result.get("ret") == true and result.get("achieved") is bool:
			_steam_answers[id] = result["achieved"]
			achieved[id] = result["achieved"]
	return achieved


# RoundManager.endscore: the cash on the double or nothing screen (set by BeginScoreLerp before the
# yes/no buttons show). RoundManager.doubled: set by BeginScoreLerp once the player went again and
# won, so cashing out now is "ach6" rather than "ach5".
func _cash_out_fields() -> Dictionary:
	var fields := {}
	var cash = _rm.get("endscore")
	if cash is int or cash is float:
		fields["cash"] = int(cash)
	var doubled = _rm.get("doubled")
	if doubled is bool:
		fields["doubled"] = doubled
	return fields


# An InteractionBranch the player can click right now.
func _allowed(branch) -> bool:
	return is_instance_valid(branch) and branch is Node and branch.get("interactionAllowed") == true


# The node is on screen, its parents included.
func _shown(node) -> bool:
	return is_instance_valid(node) and (node is CanvasItem or node is Node3D) and node.is_visible_in_tree()


# --- small helpers ---------------------------------------------------------------------------

# obj.a.b... for the fields given, each read only from a live object; null once one isn't.
func _dig(obj, fields: Array):
	for field in fields:
		if not is_instance_valid(obj):
			return null
		obj = obj.get(field)
	return obj


# ShellSpawner.sequenceArray (the shells in the gun), or null.
func _sequence():
	return _dig(_spawner, ["sequenceArray"])


# How many shells are in the gun.
func _sequence_size() -> int:
	var sequence = _sequence()
	return sequence.size() if sequence is Array else 0


# Shells in the gun that belong to the round being played (see _spent_shells).
func _shells_in_play() -> bool:
	var sequence = _sequence()
	return sequence is Array and sequence.size() > 0 and not is_same(sequence, _spent_shells)


# A side's HP from RoundManager.
func _hp(side: String) -> int:
	var value = _rm.get("health_player" if side == "Player" else "health_opponent")
	return int(value) if value != null else 0


# The starting HP of this match (the first round's), or the higher HP if unknown.
func _max_hp() -> int:
	var first = _round_at(0)
	if first != null:
		return int(first.get("startingHealth"))
	return max(_hp("Player"), _hp("Dealer"))


# The settings (RoundClass) of the game's round at index in RoundManager.roundArray, or null.
func _round_at(index):
	var rounds = _rm.get("roundArray")
	return rounds[index] if rounds is Array and index is int and index >= 0 and index < rounds.size() else null


# The settings of the round being played (RoundManager.currentRound), or null.
func _current_round():
	return _round_at(_rm.get("currentRound"))


# --- game compatibility (see REQUIRED_SCRIPTS / REQUIRED_FIELDS) ------------------------------------

# At start-up: every script the bridge looks for is still in the game.
func _check_scripts() -> void:
	for path in REQUIRED_SCRIPTS:
		if not ResourceLoader.exists(path):
			_note_missing(path.get_file())


# Once per table, right after its nodes are found: the fields the bridge reads are still on the
# game's nodes. A node the game no longer has counts as missing as a whole ("ItemManager"), its
# fields aren't checked.
func _check_fields() -> void:
	var nodes := {
		"RoundManager": _rm, "ShellSpawner": _spawner, "ItemManager": _items,
		"ItemInteraction": _interaction, "DealerIntelligence": _ai,
	}
	_round_checked = false  # RoundClass waits for the first load, see _check_round
	for name in nodes:
		var object = nodes[name]
		if object == null:
			_note_missing(name)
			continue
		for field in REQUIRED_FIELDS[name]:
			if not (field in object):
				_note_missing(name + "." + field)


# Once per table, at its first load: the round's settings still have the fields the load reads.
# Not done with the other fields when the table is found, because the game fills roundArray only
# when the dealer sits down (RoundManager.SetupRoundArray): in the bathroom it is still empty, and
# an empty list is not a game update.
func _check_round(settings: Object) -> void:
	if _round_checked:
		return
	_round_checked = true
	for field in REQUIRED_FIELDS["RoundClass"]:
		if not (field in settings):
			_note_missing("RoundClass." + field)


# Adds one missing thing and tells the advisor the whole list so far (and every new connection, see
# _update_connection). Each is listed once, however many tables are found.
func _note_missing(what: String) -> void:
	if _missing.has(what):
		return
	_missing.append(what)
	_queue(_compat_line())


# {"type":"compat","missing":[...]}: what the game lacks so far.
func _compat_line() -> Dictionary:
	return {"type": "compat", "missing": _missing}
