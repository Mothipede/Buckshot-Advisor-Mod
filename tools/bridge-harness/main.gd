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
var scenario := ""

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
	var items := _make("ItemManager", rm)
	items.itemSpawnParent = _make("", items)
	items.interaction = _make("ItemInteraction", items)
	rm.shellSpawner = spawner
	rm.itemManager = items
	rm.dealerAI = _make("DealerIntelligence" if dealer_script else "", rm)
	if rounds:
		_set_round(1, 2)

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
		if type not in ["volume", "phase", "picks", "name"]:
			lines.append(line)
