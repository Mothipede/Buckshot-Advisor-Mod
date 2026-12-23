# Drives a fake table for bridge/advisor_bridge.gd and checks what the bridge sends.
# Run by run.sh (see README.md): one scenario per run, named after "--" on the command line.
# Prints the bridge's lines, then "PASS <scenario>" or "FAIL <scenario>: <why>", and exits 0 or 1.
#
# The fake nodes in scripts/ carry the same script paths and field names as the game's own
# (res://scripts/RoundManager.gd and the rest), which is how the bridge finds and reads them.
extends Node

# Stands in for the advisor: the bridge connects here.
var server := TCPServer.new()
var peer: StreamPeerTCP
# Every line the bridge sent, plus "--- marker" lines.
var lines: Array[String] = []
# The fake RoundManager and ShellSpawner.
var rm: Node
var spawner: Node
# The item box's animation and the shotgun button, for the box scenarios.
var items: Node
var box_anim: AnimationPlayer
var desk: Control
# The shotgun, whose animations say who shoots whom.
var shotgun_anim: AnimationPlayer
var scenario := ""
# The restroom, for the pills scenarios.
var intro: Node

func _ready() -> void:
	# The scenario named after "--", "replace" by default.
	var args := OS.get_cmdline_user_args()
	scenario = args[0] if args.size() > 0 else "replace"
	if scenario == "late_advisor":
		_finish(await _check_late_advisor())
		return
	server.listen(47615, "127.0.0.1")  # the advisor's port: the bridge connects to us
	await _wait_connected()
	# "bathroom": the table is found before the dealer sits down, when the game's roundArray is
	# still empty (RoundManager.SetupRoundArray fills it later); not a sign of a game update.
	_build_table(scenario != "missing_fields", scenario != "bathroom")
	await get_tree().create_timer(1.5).timeout  # the bridge looks for the table once a second
	await _frames(10)
	if scenario == "missing_fields":
		_finish(_check_missing())
		return
	if scenario == "reconnect":
		_finish(await _check_reconnect())
		return
	if scenario.begins_with("box_"):
		_finish(await _check_box())
		return
	if scenario == "state_changes":
		_finish(await _check_state_changes())
		return

	if scenario.begins_with("pills_"):
		_finish(await _check_pills())
		return
	if scenario == "heaven":
		_finish(await _check_heaven())
		return
	if scenario == "aim":
		_finish(await _check_aim())
		return

	# Every other scenario: shells go in, the round is won with them, then a new load.
	# Load 1: 1 live, 2 blank. The dealer is cuffed and the barrel is sawn off.
	rm.dealerCuffed = true
	rm.barrelSawedOff = true
	_set_round(1, 2)
	spawner.sequenceArray = _shells(["live", "blank", "blank"])
	await _frames(10)
	# The round is won with all 3 shells still in the gun; they stay there until the next load.
	rm.health_opponent = 0
	await _frames(10)
	rm.health_opponent = 4
	_mark("next load")
	# How the next load arrives depends on the scenario.
	match scenario:
		"empty_first":
			# What the game's ShellSpawner.MainShellRoutine does: an empty gun first, then the shells.
			spawner.sequenceArray = _shells([])
			await _frames(10)
			_set_round(1, 1)
			spawner.sequenceArray = _shells(["blank", "live"])
		"replace", "bathroom":
			# Fewer shells than were left, with no empty gun in between.
			_set_round(1, 1)
			spawner.sequenceArray = _shells(["blank", "live"])
		"replace_same":
			# As many shells as were left.
			_set_round(1, 2)
			spawner.sequenceArray = _shells(["blank", "live", "blank"])
	await _frames(10)
	_mark("in place")
	spawner.sequenceArray.remove_at(0)  # a shell leaves the gun
	await _frames(10)
	spawner.sequenceArray[0] = "blank"  # an inverter
	await _frames(10)
	_finish(_check_load())

# Exactly one load for the new shells, a full table right after it (cuffs and saw included), no
# load for shells changing in place, and no complaint about the game.
func _check_load() -> String:
	var after: Array = _between("--- next load", "--- in place")
	var loads := after.filter(func(l): return l.contains("\"type\":\"load\""))
	if loads.size() != 1:
		return "%d loads for the new shells, expected 1" % loads.size()
	var at: int = after.find(loads[0])
	if at + 1 >= after.size() or not after[at + 1].contains("\"type\":\"state\""):
		return "no table snapshot right after the load"
	var state = JSON.parse_string(after[at + 1])
	if state["dealerCuffed"] != true or state["sawActive"] != true:
		return "the snapshot after the load lost the cuffs or the saw"
	if _between("--- in place", "").any(func(l): return l.contains("\"type\":\"load\"")):
		return "a shell changing in place was taken for a load"
	if lines.any(func(l): return l.contains("\"type\":\"compat\"")):
		return "the fake game has everything, but the bridge says something is missing"
	return ""

# The dealer node lost its script: the bridge lists its fields as missing.
func _check_missing() -> String:
	var compat := lines.filter(func(l): return l.contains("\"type\":\"compat\""))
	if compat.is_empty():
		return "no compat message"
	var missing: Array = JSON.parse_string(compat[-1])["missing"]
	if not missing.has("DealerIntelligence.animator_shotgun") or not missing.has("DealerIntelligence.shellEject_dealer"):
		return "the dealer's fields aren't listed: %s" % [missing]
	if missing.size() != 2:
		return "more than the dealer's fields listed: %s" % [missing]
	return ""

# The connection drops mid-load and comes back: after its hello the bridge says how many lines
# the replay of the load so far is, then sends exactly those lines again.
func _check_reconnect() -> String:
	_set_round(1, 2)
	spawner.sequenceArray = _shells(["live", "blank", "blank"])
	await _frames(10)
	spawner.sequenceArray.remove_at(0)  # a shell leaves the gun
	await _frames(10)
	var first: Array = lines.slice(lines.find(lines.filter(func(l): return l.contains("\"type\":\"load\""))[-1]))
	_mark("dropped")
	peer.disconnect_from_host()
	peer = null
	await _wait_connected()
	await get_tree().create_timer(0.5).timeout
	await _frames(10)
	var after: Array = _between("--- dropped", "")
	if after.size() < 2 or not after[0].contains("\"type\":\"hello\"") or not after[1].contains("\"type\":\"replay\""):
		return "no replay line right after the hello"
	var count: int = JSON.parse_string(after[1])["count"]
	var replayed: Array = after.slice(2, 2 + count)
	if replayed != first.slice(0, count) or count != first.size():
		return "the replay (%d lines) isn't the load so far (%d lines)" % [count, first.size()]
	return ""

# The pills in the restroom, step by step as the game's IntroManager does it: the bottle picked up,
# the choice, and two seconds after a yes the run set to double or nothing.
func _check_pills() -> String:
	var yes := scenario == "pills_yes"
	await _secs(0.5)
	intro.anim_pillflicker.play("RESET")  # the bottle picked up
	await _secs(0.6)
	_mark("answer")
	if yes:
		intro.anim_pillflicker.play("RESET")
	intro.animator_pillchoice.play("hide")
	await _frames(3)
	var phases := func(): return _between("--- answer", "").filter(func(l): return l.contains("\"type\":\"phase\"")).map(func(l): return JSON.parse_string(l)["phase"])
	if phases.call() != (["PillsTaken"] if yes else []):
		return "right after the answer: %s" % [phases.call()]
	await _secs(1.0)
	if yes:
		rm.endless = true
	else:
		intro.anim_pillflicker.play("flicker pill")
	await _secs(0.6)
	return "" if phases.call() == (["PillsTaken", "Door"] if yes else []) else "after the fade: %s" % [phases.call()]

# The table gone: nothing to say in the death scene, "Heaven" once the game is at the gates.
func _check_heaven() -> String:
	_mark("table gone")
	rm.queue_free()
	await _secs(2.5)
	var phases := func(): return _between("--- table gone", "").filter(func(l): return l.contains("\"type\":\"phase\"")).map(func(l): return JSON.parse_string(l)["phase"])
	if phases.call() != []:
		return "a phase in the death scene: %s" % [phases.call()]
	get_tree().current_scene.scene_file_path = "res://scenes/heaven.tscn"
	await _secs(2.5)
	return "" if phases.call() == ["Heaven"] else "at the gates: %s" % [phases.call()]

# The gun coming up at the player by their own hand is said at once, before any shell leaves; no
# other shot is, and a reconnect doesn't bring it back.
func _check_aim() -> String:
	_set_round(1, 2)
	spawner.sequenceArray = _shells(["live", "blank", "blank"])
	await _frames(10)
	for shot in ["player shoot dealer", "enemy shoot self", "enemy shoot player", "player shoot self"]:
		_mark(shot)
		shotgun_anim.play(shot)
		await _frames(10)
		var aims := _between("--- " + shot, "").filter(func(l): return l.contains("\"type\":\"aim\""))
		if aims.size() != (1 if shot == "player shoot self" else 0):
			return "%d aim lines for \"%s\"" % [aims.size(), shot]
	if _between("--- player shoot self", "").any(func(l): return l.contains("\"type\":\"shot\"")):
		return "a shot before the shell left"
	rm.health_player = 3
	await _frames(10)
	if not _between("--- player shoot self", "").any(func(l): return l.contains("\"type\":\"shot\"")):
		return "no shot once the health dropped"
	_mark("dropped")
	peer.disconnect_from_host()
	peer = null
	await _wait_connected()
	await get_tree().create_timer(0.5).timeout
	await _frames(10)
	if _between("--- dropped", "").any(func(l): return l.contains("\"type\":\"aim\"")):
		return "the aim came again with the replay"
	return ""

# The table line: one change, one state line, saying it; frames with nothing changed send nothing,
# and neither does the same items coming back in another order.
func _check_state_changes() -> String:
	_set_round(1, 2)
	spawner.sequenceArray = _shells(["live", "blank", "blank"])
	rm.playerData = _make("PlayerData", rm)
	await _frames(10)
	var item_a := _add_item("beer", true)
	_add_item("handsaw", false)
	await _frames(10)
	var changes := [
		["playerHp", func(): rm.health_player = 3, 3],
		["dealerHp", func(): rm.health_opponent = 2, 2],
		["playerCuffed", func(): rm.playerCuffed = true, true],
		["dealerCuffed", func(): rm.dealerCuffed = true, true],
		["sawActive", func(): rm.barrelSawedOff = true, true],
		["doubleOrNothing", func(): rm.endless = true, true],
		["itemsCarryOver", func(): rm.playerData.currentBatchIndex = 2, true],  # the run's third round
		["playerItems", func(): _add_item("beer", true), {"Beer": 2}],
		["dealerItems", func(): _add_item("cigarettes", false), {"Cigarettes": 1, "Handsaw": 1}],
		["playerItems", func(): item_a.queue_free(), {"Beer": 1}],  # used: an item line, then the state
	]
	for i in changes.size():
		var change: Array = changes[i]
		_mark("change %d" % i)
		change[1].call()
		await _frames(10)
		var states := _between("--- change %d" % i, "").filter(func(l): return l.contains("\"type\":\"state\""))
		if states.size() != 1:
			return "%d state lines for a change of %s, expected 1" % [states.size(), change[0]]
		if not states[0].contains("\"%s\":%s" % [change[0], JSON.stringify(change[2])]):
			return "the state line has the wrong %s: %s" % [change[0], states[0]]
	# The same items in another order: the dealer uses his in that order, so the new trays are sent, once.
	_mark("reordered")
	var parent: Node = items.itemSpawnParent
	parent.move_child(parent.get_child(parent.get_child_count() - 1), 0)
	await _frames(30)
	var reordered := _between("--- reordered", "").filter(func(l): return l.contains("\"type\":\"state\""))
	if reordered.size() != 1:
		return "%d state lines for items in another order, expected 1" % reordered.size()
	if not reordered[0].contains("\"dealerTray\":[\"Handsaw\",\"Cigarettes\"]") and not reordered[0].contains("\"dealerTray\":[\"Cigarettes\",\"Handsaw\"]"):
		return "the state line has the wrong trays: %s" % reordered[0]
	return ""

# An item on the table, the way the game's are: a holder whose second child names the item and side.
func _add_item(item: String, player: bool) -> Node:
	var holder := Node3D.new()
	items.itemSpawnParent.add_child(holder)
	holder.add_child(Node.new())
	var branch: Node = _make("InteractionBranch", holder)
	branch.itemName = item
	branch.isPlayerSide = player
	return holder

# The item box with the player's slots filling up. "ItemsFull" (out of space) only while the box
# still has items for the player, and then until the box is put away; the picks never go over the
# round's allowance.
#   box_full_midway      6 held, 3 to take: the 2nd fills the 8th slot, the 3rd grab is refused
#   box_last_pick_fills  4 held, 4 to take: the last pick fills the 8th slot, the box is empty
#   box_full_from_start  8 held when the box opens
func _check_box() -> String:
	await _enter_match()
	var held: int = {"box_full_midway": 6, "box_last_pick_fills": 4, "box_full_from_start": 8}[scenario]
	var allowed: int = {"box_full_midway": 3, "box_last_pick_fills": 4, "box_full_from_start": 2}[scenario]
	_set_round(1, 2)
	rm.roundArray[0].numberOfItemsToGrab = allowed
	items.numberOfOccupiedGrids = held
	items.numberOfItemsGrabbed = 0
	box_anim.play("show briefcase")
	await _secs(0.6)
	# Each pick is counted when it is taken, its slot when it is put down.
	while items.numberOfItemsGrabbed < allowed and items.numberOfOccupiedGrids < 8:
		items.numberOfItemsGrabbed += 1
		await _secs(0.3)
		items.numberOfOccupiedGrids += 1
		await _secs(0.3)
	_mark("tray done")
	# Items left but no space: the game's refused grab (counted, the worst case for the count).
	if items.numberOfItemsGrabbed < allowed:
		items.numberOfItemsGrabbed += 1
	await _secs(0.8)  # the box stays a moment before it is put away
	box_anim.play("hide briefcase")
	await _secs(0.6)
	var phases := _between("--- in match", "").filter(func(l): return l.contains("\"type\":\"phase\"")).map(func(l): return JSON.parse_string(l)["phase"])
	for line in _between("--- in match", ""):
		if line.begins_with("---"):
			continue
		var m = JSON.parse_string(line)
		if m.get("type") == "picks" and m["picks"] != "":
			var p: PackedStringArray = m["picks"].split("/")
			if int(p[0]) > int(p[1]):
				return "picks over the allowance: " + m["picks"]
	if scenario == "box_last_pick_fills":
		return "" if phases == ["Items"] else "out of space with nothing left in the box: %s" % [phases]
	if scenario == "box_full_midway":
		return "" if phases == ["Items", "ItemsFull"] else "expected Items then ItemsFull: %s" % [phases]
	return "" if phases == ["ItemsFull"] else "expected ItemsFull from the start: %s" % [phases]

# Shells in, the player's first turn, then the gun runs dry: the bridge is past the intro.
func _enter_match() -> void:
	_set_round(1, 1)
	spawner.sequenceArray = _shells(["live", "blank"])
	await _secs(0.3)
	desk.visible = true
	await _secs(0.6)
	desk.visible = false
	spawner.sequenceArray = _shells([])
	await _secs(0.6)
	_mark("in match")

# Waits, then reads what the bridge sent (the walkthrough checks every 0.25 s).
func _secs(s: float) -> void:
	await get_tree().create_timer(s).timeout
	_read()

# Prints what the bridge sent and the verdict, then quits.
func _finish(problem: String) -> void:
	_read()
	for line in lines:
		print(line)
	print("PASS " + scenario if problem == "" else "FAIL %s: %s" % [scenario, problem])
	get_tree().quit(0 if problem == "" else 1)

# The advisor starts a moment after the game (it is started by it): once it listens, the bridge
# should find it within a fraction of a second, not after its usual 2 s between tries.
func _check_late_advisor() -> String:
	await get_tree().create_timer(1.3).timeout  # the bridge has tried and failed a few times by now
	server.listen(47615, "127.0.0.1")
	var since := Time.get_ticks_msec()
	await _wait_connected()
	var waited := Time.get_ticks_msec() - since
	print("connected %d ms after the advisor started listening" % waited)
	return "" if waited <= 600 else "the bridge took %d ms to connect to a late advisor" % waited

# The lines after the marker `from`, up to the marker `to` (or the end, for "").
func _between(from: String, to: String) -> Array:
	var start := lines.find(from)
	var end := lines.find(to) if to != "" else lines.size()
	return lines.slice(start + 1, end if end >= 0 else lines.size())

# A typed shell array, as the game's sequenceArray is.
func _shells(list: Array) -> Array[String]:
	var a: Array[String] = []
	a.assign(list)
	return a

# The game's round settings for one load, as roundArray[0].
func _set_round(live: int, blank: int) -> void:
	var r = load("res://scripts/RoundClass.gd").new()
	r.amountLive = live
	r.amountBlank = blank
	rm.roundArray = [r]
	rm.currentRound = 0

# A plain node, with one of the fake scripts when given.
func _make(script: String, parent: Node) -> Node:
	var node := Node.new()
	if script != "":
		node.set_script(load("res://scripts/%s.gd" % script))
	parent.add_child(node)
	return node

# RoundManager with its spawner, item manager (table and hands) and dealer.
func _build_table(dealer_script: bool, rounds: bool) -> void:
	rm = _make("RoundManager", self)
	spawner = _make("ShellSpawner", rm)
	items = _make("ItemManager", rm)
	items.itemSpawnParent = _make("", items)
	items.interaction = _make("ItemInteraction", items)
	# The item briefcase, shown and put away by its animations.
	items.comp = _make("CompartmentManager", items)
	box_anim = AnimationPlayer.new()
	var library := AnimationLibrary.new()
	for name in ["show briefcase", "hide briefcase"]:
		var animation := Animation.new()
		animation.length = 0.05
		library.add_animation(name, animation)
	box_anim.add_animation_library("", library)
	items.comp.add_child(box_anim)
	items.comp.animator_briefcase = box_anim
	# The shotgun button, shown on the player's turn.
	desk = Control.new()
	desk.visible = false
	rm.add_child(desk)
	rm.deskUI_shotgun = desk
	rm.shellSpawner = spawner
	rm.itemManager = items
	rm.dealerAI = _make("DealerIntelligence" if dealer_script else "", rm)
	if scenario.begins_with("pills_"):
		intro = _make("IntroManager", self)
		intro.animator_camera = _animations(intro, [])
		intro.anim_pillflicker = _animations(intro, ["RESET", "flicker pill"])
		intro.animator_pillchoice = _animations(intro, ["show", "hide"])
	if dealer_script:
		shotgun_anim = _animations(rm.dealerAI, ["player shoot self", "player shoot dealer", "enemy shoot self", "enemy shoot player"])
		rm.dealerAI.animator_shotgun = shotgun_anim
	if rounds:
		_set_round(1, 2)

# An AnimationPlayer under parent with an empty animation for each name.
func _animations(parent: Node, names: Array) -> AnimationPlayer:
	var player := AnimationPlayer.new()
	var library := AnimationLibrary.new()
	for name in names:
		library.add_animation(name, Animation.new())
	player.add_animation_library("", library)
	parent.add_child(player)
	return player

# Takes in what's arrived, then a marker line to split the output by.
func _mark(what: String) -> void:
	_read()
	lines.append("--- " + what)

# Waits for the bridge to connect.
func _wait_connected() -> void:
	while peer == null:
		await get_tree().process_frame
		if server.is_connection_available():
			peer = server.take_connection()

# Lets the bridge run n frames, then reads what it sent.
func _frames(n: int) -> void:
	for i in n:
		await get_tree().process_frame
	_read()

# Collects the bridge's lines, leaving out the walkthrough and volume ones this doesn't check.
var _buf := ""
func _read() -> void:
	# Read whatever arrived and split it into lines.
	peer.poll()
	var n := peer.get_available_bytes()
	if n > 0:
		_buf += (peer.get_partial_data(n)[1] as PackedByteArray).get_string_from_utf8()
	while _buf.contains("\n"):
		var at := _buf.find("\n")
		var line := _buf.substr(0, at)
		_buf = _buf.substr(at + 1)
		var type = JSON.parse_string(line).get("type")
		# The box scenarios check the walkthrough's phases and picks too.
		var skipped := ["volume", "name"] if scenario.begins_with("box_") or scenario.begins_with("pills_") or scenario == "heaven" else ["volume", "phase", "picks", "name"]
		if type not in skipped:
			lines.append(line)
