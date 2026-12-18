# Stand-in for the game's RoundManager.gd: same path, only the fields the bridge reads.
extends Node
var health_player := 4
var health_opponent := 4
var roundArray: Array = []
var currentRound := 0
var shellSpawner: Node
var itemManager: Node
var dealerAI: Node
var playerCuffed := false
var dealerCuffed := false
var playerAboutToBreakFree := false
var barrelSawedOff := false
var currentShotgunDamage := 1
var deskUI_shotgun: Node
var endless := false
var playerData = null
