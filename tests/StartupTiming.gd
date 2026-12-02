extends SceneTree

const StartupTimingProbe = preload("res://tests/StartupTimingProbe.gd")
const DIRECT_ARGUMENT := "--direct"
const SKIP_SETUP_FOR_TEST := &"skip_first_run_for_test"

var startup_path: String

func _initialize() -> void:
	start_probe.call_deferred()

func start_probe() -> void:
	if not OS.get_cmdline_user_args().has(DIRECT_ARGUMENT):
		startup_path = ProjectSettings.get_setting("application/run/main_scene")
		node_added.connect(mark_startup)
	var probe := StartupTimingProbe.new()
	probe.open_scene = true
	root.add_child(probe)

func mark_startup(node: Node) -> void:
	if node.scene_file_path != startup_path:
		return
	node.set_meta(SKIP_SETUP_FOR_TEST, true)
	node_added.disconnect(mark_startup)
