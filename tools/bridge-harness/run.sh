#!/usr/bin/env bash
# Runs every scenario in main.gd against bridge/advisor_bridge.gd with a headless Godot 4.1.
# Usage: tools/bridge-harness/run.sh path/to/Godot_v4.1.x_linux.x86_64 (or godot.exe in Git Bash)
set -u
# The Godot executable to run with.
godot="${1:?pass the path to a Godot 4.1 executable}"
here="$(cd "$(dirname "$0")" && pwd)"
# A throwaway copy of the harness with the current bridge in it.
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cp -r "$here/project.godot" "$here/main.tscn" "$here/main.gd" "$here/scripts" "$work/"
cp "$here/../../bridge/advisor_bridge.gd" "$work/"
failed=0
for scenario in empty_first replace replace_same bathroom missing_fields late_advisor reconnect box_full_midway box_last_pick_fills box_full_from_start state_changes aim pills_yes pills_no heaven; do
	# Each scenario runs in a fresh Godot, without the last run's cache.
	rm -rf "$work/.godot"
	result="$(timeout 60 "$godot" --headless --path "$work" -- "$scenario" 2>&1 | grep -E '^(PASS|FAIL)')"
	echo "${result:-FAIL $scenario: no result (Godot error?)}"
	[[ "$result" == PASS* ]] || failed=1
done
exit $failed
