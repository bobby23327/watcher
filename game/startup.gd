extends Node

const VOYAGE_REPLAY_ARGUMENT := "voyage-replay"
const VOYAGE_REPLAY_SCENE := "res://tests/voyage_route_replay.tscn"
const OFFSHORE_SWELL_REPLAY_ARGUMENT := "offshore-swell-replay"
const OFFSHORE_SWELL_REPLAY_SCENE := "res://tests/offshore_swell_replay.tscn"
const PATROL_SCENE := "res://game/main.tscn"
const OPENING_ASSETS := "res://game/opening_assets.tscn"
const VOYAGE_CHART := "res://world/voyage/north_reach.tres"
const VOYAGE_OPENING_SCRIPT := "res://game/voyage/VoyageOpeningPlan.cs"
const OPENING_AUDIT_ARGUMENT := "--watch-opening-audit"
const CLOUD_WARMUP_SCRIPT := "res://world/weather/cloud_rendering/CloudStartupWarmup.cs"
const STARTUP_CONTROL_TIMING_ARGUMENT := "startup-control-timing"
const STARTUP_CONTROL_TIMING_SCRIPT := "res://tests/ReleaseStartupControlTiming.cs"

@export_file("*.tscn") var patrol_scene: String
@onready var opening_cover: CanvasLayer = $OpeningCover
@onready var status_label: Label = %Status
@onready var progress_bar: ProgressBar = %Progress
var progress: Array = []
var preparing := false
var loading_path: String
var opening_audit := false
var trace_opening := false
var cloud_warmup: Node
var voyage_plan: Node
var chart_pending := false
var patrol_asset: PackedScene
var landing_requests: Dictionary[StringName, String] = {}
var landing_assets: Dictionary[StringName, PackedScene] = {}

func _ready() -> void:
	var arguments := OS.get_cmdline_user_args()
	select_entry(arguments)
	opening_audit = patrol_scene == PATROL_SCENE and arguments.has(OPENING_AUDIT_ARGUMENT)
	var control_timing := patrol_scene == PATROL_SCENE and arguments.has(STARTUP_CONTROL_TIMING_ARGUMENT)
	trace_opening = opening_audit or control_timing
	if not attach_timing_probes(control_timing):
		fail("Cannot attach the formal patrol startup timing probe.")
		return
	loading_path = OPENING_ASSETS if patrol_scene == PATROL_SCENE else patrol_scene
	if not request(loading_path, "PackedScene"):
		return
	if patrol_scene == PATROL_SCENE:
		prepare_voyage_entry()

func select_entry(arguments: PackedStringArray) -> void:
	if not arguments.is_empty() and arguments[0] == OFFSHORE_SWELL_REPLAY_ARGUMENT:
		patrol_scene = OFFSHORE_SWELL_REPLAY_SCENE
	elif arguments.has(VOYAGE_REPLAY_ARGUMENT):
		patrol_scene = VOYAGE_REPLAY_SCENE

func attach_timing_probes(control_timing: bool) -> bool:
	if opening_audit:
		var probe := (load("res://tests/StartupTimingProbe.gd") as GDScript).new() as Node
		get_tree().root.add_child.call_deferred(probe)
	elif control_timing:
		return attach_startup_control_timing()
	return true

func prepare_voyage_entry() -> void:
	if not request(VOYAGE_CHART, "Resource"):
		return
	chart_pending = true
	if RenderingServer.get_rendering_device() != null:
		var warmup_error := begin_cloud_warmup()
		if warmup_error != OK:
			fail("Cannot start cloud pipeline preparation (%s)." % error_string(warmup_error))
	mark_phase("opening_assets_requested")

func request(path: String, type: String) -> bool:
	var error := ResourceLoader.load_threaded_request(path, type)
	if error != OK:
		fail("Cannot request %s (%s)." % [path, error_string(error)])
	return error == OK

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
	cloud_warmup.EnableOpeningWeatherPreparation()
	get_tree().root.add_child.call_deferred(cloud_warmup)
	return OK

func _process(_delta: float) -> void:
	if preparing:
		open_ready_patrol()
		return
	if not poll_chart() or not poll_assets():
		return
	# Present the assembly stage before the scene tree and renderer take the main thread.
	status_label.text = "正在准备巡视现场…"
	progress_bar.value = progress_bar.max_value
	preparing = true
	mark_phase("opening_assets_ready")

func poll_chart() -> bool:
	if not chart_pending:
		return true
	match ResourceLoader.load_threaded_get_status(VOYAGE_CHART):
		ResourceLoader.THREAD_LOAD_IN_PROGRESS:
			return false
		ResourceLoader.THREAD_LOAD_LOADED:
			chart_pending = false
			return prepare_landing(ResourceLoader.load_threaded_get(VOYAGE_CHART))
		_:
			fail("Failed to load the voyage chart.")
			return false

func prepare_landing(chart: Resource) -> bool:
	var script := load(VOYAGE_OPENING_SCRIPT) as CSharpScript
	if script == null:
		fail("Cannot load the voyage opening planner.")
		return false
	voyage_plan = script.new() as Node
	if voyage_plan == null or not voyage_plan.PrepareChart(chart):
		fail("Cannot prepare the opening voyage from the installed chart.")
		return false
	mark_phase("voyage_snapshot_ready")
	landing_requests = voyage_plan.GetLandingAssetsPaths()
	for key in landing_requests:
		if not request(landing_requests[key], "PackedScene"):
			return false
	return true

func poll_assets() -> bool:
	if patrol_asset == null:
		patrol_asset = poll_scene(loading_path, progress)
	for key in landing_requests:
		if landing_assets.has(key):
			continue
		var scene := poll_scene(landing_requests[key])
		if scene != null:
			landing_assets[key] = scene
	return patrol_asset != null and landing_assets.size() == landing_requests.size()

func poll_scene(path: String, scene_progress: Array = []) -> PackedScene:
	match ResourceLoader.load_threaded_get_status(path, scene_progress):
		ResourceLoader.THREAD_LOAD_IN_PROGRESS:
			if path == loading_path:
				progress_bar.value = scene_progress[0]
		ResourceLoader.THREAD_LOAD_LOADED:
			var scene := ResourceLoader.load_threaded_get(path) as PackedScene
			if scene != null:
				return scene
			fail("Expected a packed scene at %s." % path)
		_:
			fail("Failed to load patrol scene %s." % path)
	return null

func open_ready_patrol() -> void:
	if cloud_warmup != null:
		var status: Error = cloud_warmup.GetStatus()
		if status == ERR_BUSY:
			return
		if status != OK:
			fail("Cannot prepare opening render pipelines (%s)." % error_string(status))
			return
	set_process(false)
	var error := open_patrol(patrol_asset)
	if error != OK:
		fail("Cannot open %s (%s)." % [patrol_scene, error_string(error)])

func open_patrol(scene: PackedScene) -> Error:
	if patrol_scene != PATROL_SCENE:
		return get_tree().change_scene_to_packed(scene)
	var assets := scene.instantiate() as ResourcePreloader
	for key in landing_assets:
		assets.add_resource(key, landing_assets[key])
	var patrol := (assets.get_resource(&"Patrol") as PackedScene).instantiate()
	mark_phase("patrol_instantiated")
	patrol.add_child(assets)
	voyage_plan.name = &"OpeningVoyage"
	patrol.add_child(voyage_plan)
	voyage_plan = null
	patrol.set("StreamStationRegions", true)
	if opening_audit:
		patrol.set("SuspendOnFocusLoss", false)
	status_label.text = "正在准备巡视画面…"
	opening_cover.reparent(patrol)
	var error := get_tree().change_scene_to_node(patrol)
	if error != OK:
		patrol.free()
	return error

func mark_phase(phase: String) -> void:
	if trace_opening:
		print("Startup phase=", phase, " engine_ms=", Time.get_ticks_msec())

func _exit_tree() -> void:
	if is_instance_valid(voyage_plan):
		voyage_plan.free()

func fail(message: String) -> void:
	set_process(false)
	push_error(message)
	get_tree().quit(1)
