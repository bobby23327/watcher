extends SceneTree

const StartupTimingProbe = preload("res://tests/StartupTimingProbe.gd")

func _initialize() -> void:
	start_probe.call_deferred()

func start_probe() -> void:
	var probe := StartupTimingProbe.new()
	probe.open_scene = true
	root.add_child(probe)
