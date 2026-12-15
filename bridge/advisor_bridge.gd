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
#   - HP, items on the table, handcuffs, sawed-off barrel, whose turn it is
# It never sends the hidden shell order or what the dealer learns with his own items.
#
# Singleplayer only. Multiplayer uses different scripts (and up to 4 players); there the bridge
# says hello with mode "unsupported" and stays quiet.
#
# It also says where the player is in the intro and the match ({"type":"phase","phase":"Door"},
# {"type":"phase","phase":"RoundWon","round":1}, see _watch_phase), so the advisor can keep them
# company from the menu to the cash.
#
# The advisor answers with advice lines ({"type":"card",...} / {"type":"status",...}, the same
# card its overlay window shows), which the bridge draws in a small panel in the top-right
# corner of the game. F8 shows/hides it. The panel ignores the mouse, so it never blocks the table.
#
# Safety: GDScript has no try/catch, so every lookup goes through get() and is_instance_valid(),
# nothing here calls game functions that change state, and sending never blocks the game.
extends Node

const HOST := "127.0.0.1"
const PORT := 47615
const RETRY_SECONDS := 2.0
const PROTOCOL_VERSION := 2     # 2: also reads advice lines back and draws them in game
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
var _peer := StreamPeerTCP.new()
var _retry_in := 0.0
var _was_connected := false
var _outbox := PackedByteArray()        # bytes waiting to be sent, flushed a bit every frame
var _since_load: Array[String] = []     # replayed on reconnect so the advisor catches up

# ---- game nodes (found at runtime by script path) ----
var _rm: Node            # RoundManager: HP, cuffs, saw, rounds, the desk UI
var _spawner: Node       # ShellSpawner: sequenceArray, read for its SIZE only
var _items: Node         # ItemManager: itemSpawnParent holds every item on the table
var _ai: Node            # DealerIntelligence
var _interaction: Node   # ItemInteraction: the player's hands
var _dialogue: Node      # Dialogue used by BurnerPhone
var _examiners: Array[Node] = []  # ShellExamine: the shell the player's magnifier shows
var _search_in := 0.0
var _mode := ""

# ---- what we saw last frame ----
var _shell_count := 0
var _on_table := {}           # item node -> [side, item]
var _inventory := {}          # "Player"/"Dealer" -> { item: count }
var _last_state := ""
var _desk_visible := false

# ---- things in progress ----
var _pending_shot := {}       # shooter, target, hp_before, damage, sent
var _beer_by := ""            # who is drinking a beer right now
var _await_magnifier := 0.0   # seconds left to catch the player's magnifier result
var _await_phone := 0.0       # seconds left to catch the player's burner phone message
var _phone_texts := {}        # every message the phone can show -> [position, shell]
var _adrenaline_by := ""      # side that used adrenaline and may be about to steal
var _adrenaline_wait := 0.0
var _medicine := {}           # message, hp_before, wait

# ---- walkthrough: the intro, then the match (see _watch_phase) ----
const PHASE_SECONDS := 0.25   # how often to look
# The intro's phases, in the order they happen. Loading and Items share a rank: in a game that
# starts with items, the briefcase comes out between "round starting" and the shells.
const TABLE_PHASES := {"Door": 0, "Revived": 0, "Seat": 1, "Waiver": 2, "Loading": 3, "Items": 3, "Table": 4}
const LAST_ROUND := 2         # PlayerData.currentBatchIndex of the third and final round
# Once the match reaches one of these, only the phases listed may follow it at this table.
const MATCH_NEXT := {
	"Won": ["DoubleOrNothing", "CashOut", "Ending"],
	"DoubleOrNothing": ["Won", "Loading", "Items", "Table", "CashOut", "Ending"],
	"CashOut": ["Ending"],
	"Ending": [], "Lost": [], "Died": [],
}
var _phase := ""              # last phase sent: "Menu", a TABLE_PHASES or match name, or "" (nothing known)
var _phase_round := 0         # the round (1-3) sent with it, or 0
var _phase_in := 0.0
var _intro: Node              # IntroManager: the restroom and the two doors
var _saw_backroom_door := false
var _past_intro := false      # the shells have been out at this table
var _round := 0               # PlayerData.currentBatchIndex of the round being played
var _saw_cash_lid := false    # the cash briefcase's lid could be opened


func _ready() -> void:
	process_mode = Node.PROCESS_MODE_ALWAYS  # keep the connection alive on the pause menu


func _process(delta: float) -> void:
	_update_connection(delta)
	_update_game_nodes(delta)
	if is_instance_valid(_rm):
		_observe(delta)
	_flush()
	_update_panel_visibility()


# =============================================================================================
# Connection: retry quietly every RETRY_SECONDS until the advisor is listening.
# =============================================================================================

func _update_connection(delta: float) -> void:
	_peer.poll()
	var status := _peer.get_status()
	if status == StreamPeerTCP.STATUS_CONNECTED:
		if not _was_connected:
			_was_connected = true
			_outbox.clear()
			_inbox.clear()
			_queue(_hello())
			for line in _since_load:
				_queue(line)
			if _phase != "":
				_queue(_phase_line())  # after the replay, so the walkthrough has the last word
			_last_state = ""        # resend the current table and turn too
			_desk_visible = false
		_receive()
		return
	if status == StreamPeerTCP.STATUS_CONNECTING:
		return
	# Not connected (never was, refused, or the advisor closed).
	if _was_connected:
		_clear_panel()  # its advice would go stale
	_was_connected = false
	_retry_in -= delta
	if _retry_in <= 0.0:
		_retry_in = RETRY_SECONDS
		_peer.disconnect_from_host()
		_peer.connect_to_host(HOST, PORT)


func _hello() -> String:
	return JSON.stringify({"type": "hello", "version": PROTOCOL_VERSION, "mode": _mode if _mode != "" else "unsupported"})


func _send(message: Dictionary) -> void:
	var line := JSON.stringify(message)
	if message.get("type") == "load":
		_since_load.clear()
	if _since_load.size() < MAX_REPLAY:
		_since_load.append(line)
	if _was_connected:
		_queue(line)


func _queue(line: String) -> void:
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
	var sent: int = result[1]
	if sent > 0:
		_outbox = _outbox.slice(sent)


func _drop_connection() -> void:
	_outbox.clear()
	_clear_panel()
	_was_connected = false
	_peer.disconnect_from_host()
	_retry_in = RETRY_SECONDS


# =============================================================================================
# Finding the game's managers. They live in the main scene, which is rebuilt after every death,
# so look again whenever the RoundManager we had is gone.
# =============================================================================================

func _update_game_nodes(delta: float) -> void:
	if is_instance_valid(_rm):
		return
	_search_in -= delta
	if _search_in > 0.0:
		return
	_search_in = 1.0

	var root := get_tree().root
	var rm := _find_by_script(root, "res://scripts/RoundManager.gd")
	var mode := "singleplayer" if rm != null else "unsupported"
	if mode != _mode:
		_mode = mode
		if _was_connected:
			_queue(_hello())
	if rm == null:
		# No table: the main menu, or a scene with nothing to say (death screen, multiplayer).
		var menu := _find_by_script(root, "res://scripts/MenuManager.gd")
		_set_phase("Menu" if menu != null else "")
		return

	_rm = rm
	_intro = _find_by_script(root, "res://scripts/IntroManager.gd")
	_saw_backroom_door = false
	_saw_cash_lid = false
	_past_intro = false
	_phase = ""          # a new table: the walkthrough starts again (sent by _watch_phase)
	_phase_round = 0
	_phase_in = 0.0
	_spawner = _node(rm.get("shellSpawner"))
	_items = _node(rm.get("itemManager"))
	_ai = _node(rm.get("dealerAI"))
	_interaction = _node(_items.get("interaction")) if _items else null
	var phone := _find_by_script(root, "res://scripts/BurnerPhone.gd")
	_dialogue = _node(phone.get("dia")) if phone else null
	_examiners.clear()
	_find_all_by_script(root, "res://scripts/ShellExamine.gd", _examiners)

	# Shots: the shotgun animation says who shoots whom, before the shell fires. The player's and
	# the dealer's scripts each hold a reference to it; connect to both in case they differ.
	var shooting := _find_by_script(root, "res://scripts/ShotgunShooting.gd")
	for source in [_ai, shooting]:
		var anim = source.get("animator_shotgun") if is_instance_valid(source) else null
		if anim is AnimationPlayer and not anim.animation_started.is_connected(_on_shotgun_animation):
			anim.animation_started.connect(_on_shotgun_animation)
	# The player's hands say which item the player is using (beer, magnifier, phone).
	var hands = _interaction.get("animator_playerHands") if _interaction else null
	if hands is AnimationPlayer and not hands.animation_started.is_connected(_on_player_hands_animation):
		hands.animation_started.connect(_on_player_hands_animation)

	_shell_count = _sequence_size()
	_read_table()
	_last_state = ""
	_panel_has_content = false  # a new table: the last game's advice no longer applies
	_desk_visible = false
	_pending_shot = {}
	_beer_by = ""
	_adrenaline_by = ""
	_medicine = {}


func _find_by_script(node: Node, path: String) -> Node:
	var script = node.get_script()
	if script != null and script.resource_path == path:
		return node
	for child in node.get_children():
		var found := _find_by_script(child, path)
		if found != null:
			return found
	return null


func _find_all_by_script(node: Node, path: String, into: Array[Node]) -> void:
	var script = node.get_script()
	if script != null and script.resource_path == path:
		into.append(node)
	for child in node.get_children():
		_find_all_by_script(child, path, into)


func _node(value) -> Node:
	return value if is_instance_valid(value) and value is Node else null


# =============================================================================================
# Watching the game, once per frame.
# =============================================================================================

func _observe(delta: float) -> void:
	_watch_shells()
	_watch_items(delta)
	_watch_reveals(delta)
	_watch_state()
	_watch_turn()
	_watch_phase(delta)


func _on_shotgun_animation(anim_name: StringName) -> void:
	var who = SHOT_ANIMATIONS.get(String(anim_name))
	if who == null or not is_instance_valid(_rm):
		return
	_pending_shot = {
		"shooter": who[0], "target": who[1], "hp_before": _hp(who[1]),
		"damage": int(_rm.get("currentShotgunDamage")), "sent": false,
	}
	_medicine_done()  # whatever the medicine did, it's done before anyone shoots


func _on_player_hands_animation(anim_name: StringName) -> void:
	match String(anim_name):
		"player use beer":
			_beer_by = "Player"
		"player use magnifier":
			_await_magnifier = 10.0
		"player use burner phone":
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

	var count := _sequence_size()
	if count > _shell_count:
		_send_load()
	elif count == _shell_count - 1:
		_shell_left()
	_shell_count = count


func _send_load() -> void:
	var rounds = _rm.get("roundArray")
	var index = _rm.get("currentRound")
	if not (rounds is Array) or not (index is int) or index >= rounds.size() or rounds[index] == null:
		return
	var current = rounds[index]  # RoundClass: the counts the game announces at load
	_read_table()
	_pending_shot = {}
	_beer_by = ""
	_send({
		"type": "load", "live": int(current.get("amountLive")), "blank": int(current.get("amountBlank")),
		"playerHp": _hp("Player"), "dealerHp": _hp("Dealer"), "maxHp": _max_hp(),
		"playerItems": _inventory.get("Player", {}), "dealerItems": _inventory.get("Dealer", {}),
	})


func _shell_left() -> void:
	if not _pending_shot.is_empty():
		if not _pending_shot["sent"]:
			_send_shot(false)  # the HP never dropped: it was a blank
		_pending_shot = {}
		return
	if _beer_by == "":
		return  # not a shot or a beer: the game clearing the gun for the next round

	# A beer racked it out. The ejected shell is drawn in its colour.
	var manager: Node = null
	if _beer_by == "Player" and is_instance_valid(_interaction):
		manager = _node(_interaction.get("shellEject_player"))
	elif _beer_by == "Dealer" and is_instance_valid(_ai):
		manager = _node(_ai.get("shellEject_dealer"))
	_send({"type": "eject", "by": _beer_by, "result": _ejected_colour(manager)})
	_beer_by = ""


func _send_shot(live: bool) -> void:
	_pending_shot["sent"] = true
	_send({
		"type": "shot", "shooter": _pending_shot["shooter"], "target": _pending_shot["target"],
		"result": "Live" if live else "Blank", "damage": _pending_shot["damage"] if live else 0,
	})


func _ejected_colour(manager: Node):
	if manager == null:
		return null
	var mesh = manager.get("mesh")
	if not (mesh is MeshInstance3D):
		return null
	var shown = mesh.get_surface_override_material(1)
	if shown != null and shown == manager.get("mat_live"):
		return "Live"
	if shown != null and shown == manager.get("mat_blank"):
		return "Blank"
	return null


# --- items ------------------------------------------------------------------------------------

func _watch_items(delta: float) -> void:
	# Used items are freed by the game (queue_free). Items that merely moved off the table, as when
	# it is cleared between batches, are still valid nodes and don't count as used.
	for holder in _on_table:
		if not is_instance_valid(holder) or holder.is_queued_for_deletion():
			_item_used(_on_table[holder][0], _on_table[holder][1])
	_read_table()

	if _adrenaline_by != "":
		_adrenaline_wait -= delta
		var stealing: bool = is_instance_valid(_interaction) and bool(_interaction.get("stealing"))
		if _adrenaline_wait <= 0.0 and not stealing:  # took nothing (the steal timer ran out)
			_send({"type": "item", "by": _adrenaline_by, "item": "Adrenaline"})
			_adrenaline_by = ""
	if not _medicine.is_empty():
		_medicine["wait"] -= delta
		if _hp(_medicine["message"]["by"]) != _medicine["hp_before"] or _medicine["wait"] <= 0.0:
			_medicine_done()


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
	var parent = _items.get("itemSpawnParent") if is_instance_valid(_items) else null
	if not (parent is Node):
		return
	var in_hand = _items.get("activeItem")  # an item the player is still carrying from the briefcase
	for holder in parent.get_children():
		if holder.is_queued_for_deletion() or holder.get_child_count() < 2:
			continue
		var branch = holder.get_child(1)
		var item = ITEM_NAMES.get(str(branch.get("itemName")))
		if item == null:
			continue
		var players := bool(branch.get("isPlayerSide"))
		if not players and is_instance_valid(in_hand) and holder == in_hand:
			continue
		var side := "Player" if players else "Dealer"
		_on_table[holder] = [side, item]
		_inventory[side][item] = _inventory[side].get(item, 0) + 1


# --- the player's own reveals ------------------------------------------------------------------

func _watch_reveals(delta: float) -> void:
	if _await_magnifier > 0.0:
		_await_magnifier -= delta
		for examiner in _examiners:
			var colour = _examined_colour(examiner)
			if colour != null:
				_send({"type": "reveal", "position": 0, "shell": colour, "source": "MagnifyingGlass"})
				_await_magnifier = 0.0
				break
	if _await_phone > 0.0:
		_await_phone -= delta
		var label = _dialogue.get("dialogueUI") if is_instance_valid(_dialogue) else null
		if label is Label and label.visible and _phone_texts.has(label.text):
			var found: Array = _phone_texts[label.text]
			_send({"type": "reveal", "position": found[0], "shell": found[1], "source": "BurnerPhone"})
			_await_phone = 0.0


# ShellExamine shows the chambered shell in the player's hand, coloured live or blank.
func _examined_colour(examiner: Node):
	if not is_instance_valid(examiner):
		return null
	var shell_parent = examiner.get("shellParent")
	var mesh = examiner.get("mesh")
	if not (shell_parent is Node3D and shell_parent.visible and mesh is MeshInstance3D):
		return null
	var shown = mesh.get_surface_override_material(1)
	if shown != null and shown == examiner.get("mat_live"):
		return "Live"
	if shown != null and shown == examiner.get("mat_blank"):
		return "Blank"
	return null


# The burner phone puts "<Nth shell>\n... <live/blank>" on screen (BurnerPhone.SendDialogue).
# Build every message it could show, the same way the game does (so any language works).
func _build_phone_texts() -> void:
	_phone_texts = {}
	for position in range(1, 7):  # SEQUENCE2..SEQUENCE7 = the 2nd..7th shell
		var which := tr(tr("SEQUENCE%d" % (position + 1)))
		_phone_texts[which + "\n... " + tr(tr("LIVEROUND") % "")] = [position, "Live"]
		_phone_texts[which + "\n... " + tr(tr("BLANKROUND") % "")] = [position, "Blank"]


# --- table state and turn -----------------------------------------------------------------------

func _watch_state() -> void:
	var state := _state_message()
	var line := JSON.stringify(state)
	if line != _last_state:
		_last_state = line
		_send(state)


func _state_message() -> Dictionary:
	# The game keeps "cuffed" true during the skipped turn too; the advisor wants "will skip next turn".
	var player_cuffed := bool(_rm.get("playerCuffed")) and not bool(_rm.get("playerAboutToBreakFree"))
	var dealer_cuffed := bool(_rm.get("dealerCuffed")) and not (is_instance_valid(_ai) and bool(_ai.get("dealerAboutToBreakFree")))
	return {
		"type": "state", "playerHp": _hp("Player"), "dealerHp": _hp("Dealer"), "maxHp": _max_hp(),
		"playerItems": _inventory.get("Player", {}), "dealerItems": _inventory.get("Dealer", {}),
		"playerCuffed": player_cuffed, "dealerCuffed": dealer_cuffed,
		"sawActive": bool(_rm.get("barrelSawedOff")),
	}


# The game shows the shotgun button (RoundManager.SetupDeskUI) whenever the player may act:
# at the start of their turn and again after each item they use.
func _watch_turn() -> void:
	var desk = _rm.get("deskUI_shotgun")
	# is_visible_in_tree, not .visible: the button keeps visible = true while its parent panel is
	# hidden, so only this tells us it is really on screen.
	var visible: bool = is_instance_valid(desk) and desk is CanvasItem and desk.is_visible_in_tree()
	if visible and not _desk_visible:
		_send({"type": "turn", "side": "Player"})
	_desk_visible = visible


# --- the intro, step by step -------------------------------------------------------------------
# Where the player is before the first load, read from what the game's own scripts switch on:
#   Door     the restroom (IntroManager), until the backroom door has been used
#   Seat     IntroManager.intbranch_backroomdoor was clickable and no longer is: walking in to the
#            table, the dealer arriving
#   Waiver   Signature (RoundManager.sign) offers the waiver (intrbranch_waiver clickable) or shows
#            the name machine (btnParent_signature / parent_signatureMachineMainParent)
#   Loading  RoundManager.lerping: MainBatchSetup is past the greeting and the round is starting
#            (also right after the waiver is signed, since that is what comes next)
#   Items    while loading, the item briefcase is out (CompartmentManager "show briefcase")
#   Table    the shells are on the table (ShellSpawner.sequenceArray): the advisor takes over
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
	_phase_in -= delta
	if _phase_in > 0.0:
		return
	_phase_in = PHASE_SECONDS
	if _past_intro:
		var phase := _match_phase()
		var allowed = MATCH_NEXT.get(_phase)
		if allowed == null or phase in allowed:
			var number := 0
			if phase == "RoundWon" or phase == "Died":
				number = _round + 1
			_set_phase(phase, number)
		return
	var detected := _table_phase(_saw_backroom_door and not door_open)
	var rank: int = TABLE_PHASES.get(detected, -1)
	var current: int = TABLE_PHASES.get(_phase, -1)
	if rank >= current:
		if detected == "Table":
			_past_intro = true
			_round = _batch_index()
		_set_phase(detected, _batch_index() + 1 if detected == "Revived" else 0)


func _table_phase(through_backroom_door: bool) -> String:
	if _sequence_size() > 0:
		return "Table"
	if _rm.get("lerping") == true:
		return "Items" if _briefcase_out() else "Loading"
	if _phase == "Waiver" and _waiver_signed():
		return "Loading"
	if _waiver_open(through_backroom_door):
		return "Waiver"
	if through_backroom_door:
		return "Seat"
	return "Revived" if _revived() else "Door"


# After the intro, checked in this order:
#   Died / Lost      health_player is 0. Lost when DeathManager.MainDeathRoutine ends the match: the
#                    player's wire is cut (RoundManager.wireIsCut_player) or in double or nothing
#   RoundWon / Won   health_opponent is 0; Won in the last round. It stays 0 through everything
#                    after the last round, so only then look for:
#     Ending           BriefcaseMachine.intbranch_lid was clickable and no longer is (OpenLid)
#     CashOut          the cash briefcase's latches or lid are clickable (BriefcaseMachine.MainRoutine)
#     DoubleOrNothing  RoundManager.intbranch_yes is clickable (BeginScoreLerp until Response)
#   Table            shells in the gun, both alive: the advice takes over
#   FinalRound       between loads of the last round, before the defibrillator cutter is set up
#                    (RoundManager.defibCutterReady), not in double or nothing (RoundManager.endless)
#   Items / Loading  as in the intro
func _match_phase() -> String:
	if _hp("Player") <= 0:
		return "Lost" if _rm.get("wireIsCut_player") == true or _rm.get("endless") == true else "Died"
	if _hp("Dealer") <= 0:
		# "Yes" to double or nothing starts over at round 1 at once; "no" leaves the index alone.
		if _phase == "DoubleOrNothing" and _batch_index() == 0:
			return "Loading"
		if _round < LAST_ROUND:
			return "RoundWon"
		if _saw_cash_lid and not _cash_lid_open():
			return "Ending"
		var brief = _rm.get("brief")
		if _cash_lid_open() or (is_instance_valid(brief) \
				and (_allowed(brief.get("intbranch_L")) or _allowed(brief.get("intbranch_R")))):
			return "CashOut"
		if _allowed(_rm.get("intbranch_yes")):
			return "DoubleOrNothing"
		return "Won"
	# Only while both are alive: after a win the game moves on to the next round before the new
	# health is set, and the round just won must keep its number.
	_round = _batch_index()
	if _sequence_size() > 0:
		return "Table"
	if _round == LAST_ROUND and _rm.get("endless") != true and _rm.get("defibCutterReady") != true:
		return "FinalRound"
	return "Items" if _briefcase_out() else "Loading"


func _cash_lid_open() -> bool:
	var brief = _rm.get("brief")
	return is_instance_valid(brief) and _allowed(brief.get("intbranch_lid"))


func _batch_index() -> int:
	var data = _rm.get("playerData")
	var index = data.get("currentBatchIndex") if is_instance_valid(data) else null
	return index if index is int else 0


func _revived() -> bool:
	var data = _rm.get("playerData")
	return is_instance_valid(data) and data.get("playerEnteringFromDeath") == true \
		and data.get("enteringFromTrueDeath") != true


func _backroom_door_open() -> bool:
	return is_instance_valid(_intro) and _allowed(_intro.get("intbranch_backroomdoor"))


func _waiver_open(through_backroom_door: bool) -> bool:
	# Only once the player is past the backroom door, in case the scene leaves any of these on.
	if not through_backroom_door:
		return false
	var signature = _rm.get("sign")
	if not is_instance_valid(signature):
		return false
	if _shown(signature.get("btnParent_signature")) or _shown(signature.get("parent_signatureMachineMainParent")):
		return true
	return _allowed(signature.get("intrbranch_waiver"))


func _waiver_signed() -> bool:
	var data = _rm.get("playerData")
	return is_instance_valid(data) and data.get("hasSignedWaiver") == true


func _briefcase_out() -> bool:
	var compartment = _items.get("comp") if is_instance_valid(_items) else null
	var anim = compartment.get("animator_briefcase") if is_instance_valid(compartment) else null
	return is_instance_valid(anim) and anim is AnimationPlayer and anim.assigned_animation == "show briefcase"


func _set_phase(phase: String, number: int = 0) -> void:
	if phase == _phase and number == _phase_round:
		return
	_phase = phase
	_phase_round = number
	if phase == "Menu":
		_panel_has_content = false  # back at the menu: the last table's card no longer applies
	if phase != "" and _was_connected:
		_queue(_phase_line())  # not part of the load replay: on reconnect only the latest is sent


# {"type":"phase","phase":"RoundWon","round":1}; "round" only when the phase has one.
func _phase_line() -> String:
	var message := {"type": "phase", "phase": _phase}
	if _phase_round > 0:
		message["round"] = _phase_round
	return JSON.stringify(message)


# An InteractionBranch the player can click right now.
func _allowed(branch) -> bool:
	return is_instance_valid(branch) and branch is Node and branch.get("interactionAllowed") == true


func _shown(node) -> bool:
	if not is_instance_valid(node):
		return false
	if node is CanvasItem or node is Node3D:
		return node.is_visible_in_tree()
	return false


# --- small helpers ---------------------------------------------------------------------------

func _sequence_size() -> int:
	var sequence = _spawner.get("sequenceArray") if is_instance_valid(_spawner) else null
	return sequence.size() if sequence is Array else 0


func _hp(side: String) -> int:
	var value = _rm.get("health_player" if side == "Player" else "health_opponent")
	return int(value) if value != null else 0


func _max_hp() -> int:
	var rounds = _rm.get("roundArray")
	if rounds is Array and rounds.size() > 0 and rounds[0] != null:
		return int(rounds[0].get("startingHealth"))
	return max(_hp("Player"), _hp("Dealer"))


# =============================================================================================
# Advice from the advisor, drawn inside the game.
# Lines are {"type":"card","card":{...},"howItWorks":[...]}, {"type":"why","why":[...]} (the overlay window's AdviceCard,
# see Core/Bridge/InGameAdviceSink.cs) or {"type":"status","status":"..."}. Everything here only
# builds plain Control nodes on our own CanvasLayer; nothing touches the game's nodes.
# =============================================================================================

const PANEL_LAYER := 100         # above the game's own UI
const PANEL_TOGGLE_KEY := KEY_F8
const INFO_TOGGLE_KEY := KEY_F9
const MAX_INBOX := 256 * 1024    # bytes; a line longer than this is garbage, throw it away
const PANEL_WIDTH := 300.0
const COLOUR_LIVE := Color(0.85, 0.16, 0.12)
const COLOUR_BLANK := Color(0.2, 0.42, 0.9)
const COLOUR_UNKNOWN := Color(0.42, 0.42, 0.42)
const COLOUR_TEXT := Color(0.95, 0.92, 0.85)
const COLOUR_DIM := Color(0.68, 0.64, 0.58)

var _inbox := PackedByteArray()
var _panel_layer: CanvasLayer
var _panel: PanelContainer
var _heading_label: Label
var _move_label: Label
var _odds_label: Label
var _shell_row: HBoxContainer
var _others_label: Label
var _info_label: Label
var _why := PackedStringArray()
var _how_it_works := PackedStringArray()
var _panel_has_content := false
var _panel_hidden_by_player := false


func _input(event: InputEvent) -> void:
	if not (event is InputEventKey) or not event.pressed or event.echo:
		return
	if event.keycode == PANEL_TOGGLE_KEY:
		_panel_hidden_by_player = not _panel_hidden_by_player
	elif event.keycode == INFO_TOGGLE_KEY and is_instance_valid(_info_label):
		_info_label.visible = not _info_label.visible and _info_label.text != ""


# Reads whatever the advisor has sent, without ever waiting.
func _receive() -> void:
	var available := _peer.get_available_bytes()
	if available <= 0:
		return
	var result: Array = _peer.get_partial_data(available)
	if result[0] != OK:
		return
	_inbox.append_array(result[1])
	while true:
		var end := _inbox.find(10)  # "\n"
		if end < 0:
			break
		var line := _inbox.slice(0, end).get_string_from_utf8()
		_inbox = _inbox.slice(end + 1)
		_on_advisor_line(line)
	if _inbox.size() > MAX_INBOX:
		_inbox.clear()


func _on_advisor_line(line: String) -> void:
	var json := JSON.new()
	if json.parse(line) != OK:
		return
	var data = json.data
	if typeof(data) != TYPE_DICTIONARY:
		return
	match str(data.get("type", "")):
		"card":
			var card = data.get("card")
			if typeof(card) == TYPE_DICTIONARY:
				_show_card(card, data.get("howItWorks", []))
		"why":
			_show_why(data.get("why", []))
		"status":
			_show_status(str(data.get("status", "")))


# The overlay window's own card (Core/Overlay/AdviceCard.cs), already worded: both displays say
# the same thing.
func _show_card(card: Dictionary, how_it_works) -> void:
	_ensure_panel()
	_heading_label.text = str(card.get("headlineLabel", "")).to_upper()
	_move_label.text = str(card.get("headline", ""))
	var odds := PackedStringArray()
	if str(card.get("winPercent", "")) != "":
		odds.append("You win %s (%s)" % [str(card.get("winPercent", "")), str(card.get("certainty", ""))])
	if str(card.get("shellLine", "")) != "":
		odds.append(str(card.get("shellLine", "")))
	_odds_label.text = "\n".join(odds)
	_odds_label.visible = not odds.is_empty()

	# Runner-up moves, worded as what would happen, not as advice.
	var lines := PackedStringArray()
	var alternatives = card.get("alternatives", [])
	if typeof(alternatives) == TYPE_ARRAY:
		for alternative in alternatives:
			if typeof(alternative) == TYPE_DICTIONARY:
				lines.append("%s: %s" % [str(alternative.get("move", "")), str(alternative.get("winPercent", ""))])
	if not lines.is_empty():
		lines.insert(0, str(card.get("alternativesHeading", "")) + ":")
	_others_label.text = "\n".join(lines)
	_others_label.visible = not lines.is_empty()

	_how_it_works = PackedStringArray()
	if typeof(how_it_works) == TYPE_ARRAY:
		for paragraph in how_it_works:
			_how_it_works.append(str(paragraph))
	_why = PackedStringArray()  # a new card: the last position's reasons no longer apply
	_fill_info()

	_fill_shells(card.get("shells", []))
	_panel_has_content = true


# Why each shown move scores what it does; arrives a moment after its card.
func _show_why(lines) -> void:
	_why = PackedStringArray()
	if typeof(lines) == TYPE_ARRAY:
		for line in lines:
			_why.append(str(line))
	if is_instance_valid(_info_label):
		_fill_info()


# F9: the reasons for this position first, then how the numbers work in general.
func _fill_info() -> void:
	var paragraphs := PackedStringArray()
	paragraphs.append_array(_why)
	paragraphs.append_array(_how_it_works)
	_info_label.text = "\n\n".join(paragraphs)
	if paragraphs.is_empty():
		_info_label.visible = false


func _show_status(text: String) -> void:
	_ensure_panel()
	_heading_label.text = "BUCKSHOT ADVISOR"
	_move_label.text = text
	_odds_label.visible = false
	_others_label.visible = false
	_info_label.visible = false
	_info_label.text = ""
	_why = PackedStringArray()
	_how_it_works = PackedStringArray()
	_fill_shells([])
	_panel_has_content = text != ""


func _clear_panel() -> void:
	_panel_has_content = false
	_inbox.clear()


# One small bar per shell, chambered shell first: red live, blue blank, grey unknown. The card's
# shells are already worked out (seen, or the only thing the counts allow).
func _fill_shells(shells) -> void:
	for child in _shell_row.get_children():
		child.queue_free()
	var count := 0
	if typeof(shells) == TYPE_ARRAY:
		for shell in shells:
			var bar := ColorRect.new()
			match str(shell):
				"Live": bar.color = COLOUR_LIVE
				"Blank": bar.color = COLOUR_BLANK
				_: bar.color = COLOUR_UNKNOWN
			bar.custom_minimum_size = Vector2(12, 26)
			bar.mouse_filter = Control.MOUSE_FILTER_IGNORE
			_shell_row.add_child(bar)
			count += 1
	_shell_row.visible = count > 0

func _update_panel_visibility() -> void:
	if not is_instance_valid(_panel):
		return
	# At the table, and on the main menu for the walkthrough's first step; never in multiplayer.
	var in_game := is_instance_valid(_rm) or _phase == "Menu"
	_panel.visible = _panel_has_content and _was_connected and in_game and not _panel_hidden_by_player


func _ensure_panel() -> void:
	if is_instance_valid(_panel):
		return
	_panel_layer = CanvasLayer.new()
	_panel_layer.layer = PANEL_LAYER
	add_child(_panel_layer)

	_panel = PanelContainer.new()
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel.visible = false
	var style := StyleBoxFlat.new()
	style.bg_color = Color(0.06, 0.05, 0.05, 0.85)
	style.border_color = Color(0.55, 0.1, 0.07, 0.95)
	style.set_border_width_all(2)
	style.set_corner_radius_all(4)
	style.set_content_margin_all(12)
	_panel.add_theme_stylebox_override("panel", style)
	# Pinned to the top-right corner, growing left and down as the text needs.
	_panel.anchor_left = 1.0
	_panel.anchor_right = 1.0
	_panel.anchor_top = 0.0
	_panel.anchor_bottom = 0.0
	_panel.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	_panel.grow_vertical = Control.GROW_DIRECTION_END
	_panel.offset_right = -16.0
	_panel.offset_left = -16.0 - PANEL_WIDTH
	_panel.offset_top = 16.0
	_panel.custom_minimum_size = Vector2(PANEL_WIDTH, 0)
	_panel_layer.add_child(_panel)

	var box := VBoxContainer.new()
	box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_theme_constant_override("separation", 6)
	_panel.add_child(box)

	_heading_label = _make_label(box, 12, COLOUR_DIM, false)
	_move_label = _make_label(box, 22, COLOUR_TEXT, true)
	_odds_label = _make_label(box, 15, COLOUR_TEXT, false)
	_shell_row = HBoxContainer.new()
	_shell_row.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_shell_row.add_theme_constant_override("separation", 4)
	box.add_child(_shell_row)
	_others_label = _make_label(box, 13, COLOUR_DIM, false)
	_info_label = _make_label(box, 12, COLOUR_DIM, false)
	_info_label.visible = false
	var hint := _make_label(box, 11, COLOUR_DIM, false)
	hint.text = "F8 hide  |  F9 why these numbers"


func _make_label(parent: Control, size: int, colour: Color, bold: bool) -> Label:
	var label := Label.new()
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size = Vector2(PANEL_WIDTH - 24.0, 0)
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", colour)
	if bold:
		# The default font has no bold face; an outline in the same colour thickens the strokes.
		label.add_theme_constant_override("outline_size", 3)
		label.add_theme_color_override("font_outline_color", colour)
	parent.add_child(label)
	return label

