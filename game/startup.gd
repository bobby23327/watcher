extends Node

const VOYAGE_REPLAY_ARGUMENT := "voyage-replay"
const VOYAGE_REPLAY_SCENE := "res://tests/voyage_route_replay.tscn"
const OFFSHORE_SWELL_REPLAY_ARGUMENT := "offshore-swell-replay"
const OFFSHORE_SWELL_REPLAY_SCENE := "res://tests/offshore_swell_replay.tscn"
const PATROL_SCENE := "res://game/main.tscn"
const OPENING_ASSETS := "res://game/opening_assets.tscn"
const OPENING_AUDIT_ARGUMENT := "--watch-opening-audit"
const OPENING_AUDIT_SCRIPT := "res://tests/StartupTimingProbe.gd"
const CLOUD_WARMUP_SCRIPT := "res://world/weather/cloud_rendering/CloudStartupWarmup.cs"
const STARTUP_CONTROL_TIMING_ARGUMENT := "startup-control-timing"
const STARTUP_CONTROL_TIMING_SCRIPT := "res://tests/ReleaseStartupControlTiming.cs"
const SKIP_SETUP_FOR_TEST := &"skip_first_run_for_test"

enum LoadStage { READING, LOADED, PREPARING }

@export_file("*.tscn") var patrol_scene: String
@onready var opening_cover: CanvasLayer = $OpeningCover
@onready var status_label: Label = %Status
@onready var progress_bar: ProgressBar = %Progress
@onready var setup: Control = %FirstRun
@onready var loading: Control = %Loading
var progress: Array = []
var load_stage := LoadStage.READING
var setup_pending := false
var preparing: bool:
	get: return load_stage == LoadStage.PREPARING
var loading_path: String
var opening_audit := false
var opening_timing := false
var cloud_warmup: Node

func _ready() -> void:
	var arguments := OS.get_cmdline_user_args()
	select_destination(arguments)
	opening_audit = patrol_scene == PATROL_SCENE and arguments.has(OPENING_AUDIT_ARGUMENT)
	var control_timing := patrol_scene == PATROL_SCENE and arguments.has(STARTUP_CONTROL_TIMING_ARGUMENT)
	opening_timing = opening_audit or control_timing
	trace_opening_phase("startup_ready")
	if opening_audit and not attach_opening_audit():
		fail("Cannot attach the formal patrol opening audit.")
		return
	if not opening_audit and control_timing and not attach_startup_control_timing():
		fail("Cannot attach the formal patrol startup timing probe.")
		return
	if request_opening():
		begin_setup(opening_audit or control_timing)

func select_destination(arguments: PackedStringArray) -> void:
	if not arguments.is_empty() and arguments[0] == OFFSHORE_SWELL_REPLAY_ARGUMENT:
		patrol_scene = OFFSHORE_SWELL_REPLAY_SCENE
	elif arguments.has(VOYAGE_REPLAY_ARGUMENT):
		patrol_scene = VOYAGE_REPLAY_SCENE

func request_opening() -> bool:
	# Use one resource load so shared material and shader dependencies load once.
	loading_path = OPENING_ASSETS if patrol_scene == PATROL_SCENE else patrol_scene
	if patrol_scene == PATROL_SCENE and RenderingServer.get_rendering_device() != null:
		var warmup_error := begin_cloud_warmup()
		if warmup_error != OK:
			fail("Cannot start cloud pipeline preparation (%s)." % error_string(warmup_error))
			return false
	var error := ResourceLoader.load_threaded_request(loading_path, "PackedScene")
	if error == OK:
		trace_opening_phase("opening_assets_requested")
		return true
	fail("Cannot request %s (%s)." % [loading_path, error_string(error)])
	return false

func attach_opening_audit() -> bool:
	var script := load(OPENING_AUDIT_SCRIPT) as GDScript
	if script == null:
		return false
	var probe := script.new() as Node
	if probe == null:
		return false
	get_tree().root.add_child.call_deferred(probe)
	return true

func attach_startup_control_timing() -> bool:
	var script := load(STARTUP_CONTROL_TIMING_SCRIPT) as CSharpScript
	if script == null:
		return false
	var probe := script.new() as Node
	if probe == null:
		return false
	get_tree().root.add_child.call_deferred(probe)
	return true

func begin_cloud_warmup() -> Error:
	var script := load(CLOUD_WARMUP_SCRIPT) as CSharpScript
	if script == null:
		return ERR_CANT_OPEN
	cloud_warmup = script.new() as Node
	if cloud_warmup == null:
		return ERR_CANT_CREATE
	get_tree().root.add_child.call_deferred(cloud_warmup)
	return OK

func begin_setup(timing_requested: bool) -> void:
	var error := setup.connect(&"Completed", finish_setup, CONNECT_ONE_SHOT)
	if error != OK:
		fail("Cannot bind first-run settings (%s)." % error_string(error))
		return
	var bypass := patrol_scene != PATROL_SCENE or timing_requested or has_meta(SKIP_SETUP_FOR_TEST) \
		or setup.get_parent().has_meta(SKIP_SETUP_FOR_TEST)
	var pending: Variant = setup.call(&"Begin", bypass)
	if pending is not bool:
		fail("Cannot initialize first-run settings.")
		return
	setup_pending = pending
	loading.visible = not setup_pending

func finish_setup() -> void:
	setup_pending = false
	loading.show()

func _process(_delta: float) -> void:
	if preparing:
		open_ready_patrol()
		return
	if load_stage == LoadStage.READING:
		poll_patrol_request()
	if load_stage == LoadStage.LOADED and not setup_pending:
		# Present the assembly stage before the scene tree and renderer take the main thread.
		status_label.text = "UI_STARTUP_ASSEMBLING"
		progress_bar.value = progress_bar.max_value
		load_stage = LoadStage.PREPARING

func poll_patrol_request() -> void:
	match ResourceLoader.load_threaded_get_status(loading_path, progress):
		ResourceLoader.THREAD_LOAD_IN_PROGRESS:
			progress_bar.value = progress[0]
		ResourceLoader.THREAD_LOAD_LOADED:
			trace_opening_phase("opening_assets_ready")
			load_stage = LoadStage.LOADED
		_:
			fail("Failed to load patrol scene %s." % loading_path)

func open_ready_patrol() -> void:
	if cloud_warmup != null:
		var status: Error = cloud_warmup.GetStatus()
		if status == ERR_BUSY:
			return
		if status != OK:
			fail("Cannot prepare cloud pipelines (%s)." % error_string(status))
			return
		trace_opening_phase("cloud_warmup_ready")
	set_process(false)
	var scene: PackedScene = ResourceLoader.load_threaded_get(loading_path)
	if scene == null:
		fail("Cannot retrieve %s." % loading_path)
		return
	var error := open_patrol(scene)
	if error != OK:
		fail("Cannot open %s (%s)." % [patrol_scene, error_string(error)])

func open_patrol(scene: PackedScene) -> Error:
	if patrol_scene != PATROL_SCENE:
		return get_tree().change_scene_to_packed(scene)
	var opening := scene.instantiate()
	var assets := opening as ResourcePreloader
	if assets == null:
		if opening != null:
			opening.free()
		return ERR_CANT_CREATE
	var patrol_resource := assets.get_resource(&"Patrol") as PackedScene
	if patrol_resource == null:
		assets.free()
		return ERR_CANT_OPEN
	var patrol := patrol_resource.instantiate()
	if patrol == null:
		assets.free()
		return ERR_CANT_CREATE
	trace_opening_phase("patrol_assembled")
	patrol.add_child(assets)
	patrol.set("StreamStationRegions", true)
	if opening_audit:
		patrol.set("SuspendOnFocusLoss", false)
	status_label.text = "UI_STARTUP_DRAWING"
	opening_cover.reparent(patrol)
	var error := get_tree().change_scene_to_node(patrol)
	if error != OK:
		patrol.free()
	return error

func trace_opening_phase(phase: String) -> void:
	if opening_timing:
		print("Startup phase=", phase, " engine_ms=", Time.get_ticks_msec())

func fail(message: String) -> void:
	set_process(false)
	push_error(message)
	get_tree().quit(1)
