# Stand-in for the game's ItemManager.gd: same path, only the fields the bridge reads.
extends Node
var itemSpawnParent: Node
var interaction: Node
var numberOfOccupiedGrids := 0
var numberOfItemsGrabbed := 0
var comp: Node
var speaker_god: AudioStreamPlayer2D
