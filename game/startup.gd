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
const OPENING_AUDIT_SCRIPT := "res://tests/StartupTimingProbe.gd"
const CLOUD_WARMUP_SCRIPT := "res://world/weather/cloud_rendering/CloudStartupWarmup.cs"
const STARTUP_CONTROL_TIMING_ARGUMENT := "startup-control-timing"
const STARTUP_CONTROL_TIMING_SCRIPT := "res://tests/ReleaseStartupControlTiming.cs"
const SHOAL_AUDIT_ARGUMENT := "shoal-islands-audit"
const SHOAL_AUDIT_SCRIPT := "res://tests/ReleaseShoalAudit.cs"
const SKIP_SETUP_FOR_TEST := &"skip_first_run_for_test"

enum LoadStage { READING, LOADED, PREPARING, ASSEMBLING }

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
	get: return load_stage == LoadStage.ASSEMBLING
var loading_path: String
var opening_audit := false
var trace_opening := false
var cloud_warmup: Node
var cloud_warmup_ready := false
var shown_warmup_status := ERR_UNAVAILABLE
var shows_native_status := false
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
	var shoal_audit := patrol_scene == PATROL_SCENE and arguments.has(SHOAL_AUDIT_ARGUMENT)
	trace_opening = opening_audit or control_timing or arguments.has("--render-stages")
	mark_phase("startup_ready")
	if not attach_timing_probes(control_timing, shoal_audit):
		fail("Cannot attach the formal patrol startup timing probe.")
		return
	loading_path = OPENING_ASSETS if patrol_scene == PATROL_SCENE else patrol_scene
	if not request(loading_path, "PackedScene"):
		return
	if patrol_scene == PATROL_SCENE and not prepare_voyage_entry():
		return
	mark_phase("opening_assets_requested")
	begin_setup(opening_audit or control_timing or shoal_audit)

func select_entry(arguments: PackedStringArray) -> void:
	if not arguments.is_empty() and arguments[0] == OFFSHORE_SWELL_REPLAY_ARGUMENT:
		patrol_scene = OFFSHORE_SWELL_REPLAY_SCENE
	elif arguments.has(VOYAGE_REPLAY_ARGUMENT):
		patrol_scene = VOYAGE_REPLAY_SCENE

func attach_timing_probes(control_timing: bool, shoal_audit: bool = false) -> bool:
	if opening_audit:
		return attach_probe(load(OPENING_AUDIT_SCRIPT) as GDScript)
	elif control_timing:
		return attach_probe(load(STARTUP_CONTROL_TIMING_SCRIPT) as CSharpScript)
	elif shoal_audit:
		return attach_probe(load(SHOAL_AUDIT_SCRIPT) as CSharpScript)
	return true

func prepare_voyage_entry() -> bool:
	if not request(VOYAGE_CHART, "Resource"):
		return false
	chart_pending = true
	if RenderingServer.get_rendering_device() != null:
		var warmup_error := begin_cloud_warmup()
		if warmup_error != OK:
			fail("Cannot start cloud pipeline preparation (%s)." % error_string(warmup_error))
			return false
	return true

func request(path: String, type: String) -> bool:
	var error := ResourceLoader.load_threaded_request(path, type)
	if error != OK:
		fail("Cannot request %s (%s)." % [path, error_string(error)])
	return error == OK

func attach_probe(script: Script) -> bool:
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
	attach_cloud_warmup.call_deferred()
	return OK

func attach_cloud_warmup() -> void:
	if is_inside_tree() and is_instance_valid(cloud_warmup):
		get_tree().root.add_child(cloud_warmup)

func _process(_delta: float) -> void:
	if preparing:
		open_ready_patrol()
		return
	var warmup_status := poll_warmup()
	if warmup_status != OK and warmup_status != ERR_BUSY:
		fail("Cannot prepare opening render pipelines (%s)." % error_string(warmup_status))
		return
	if load_stage == LoadStage.READING and poll_chart() and poll_assets():
		load_stage = LoadStage.LOADED
		mark_phase("opening_assets_ready")
	if (load_stage == LoadStage.LOADED or load_stage == LoadStage.PREPARING) and not setup_pending:
		prepare_assembly(warmup_status)

func poll_warmup() -> Error:
	if cloud_warmup == null or cloud_warmup_ready:
		return OK
	var status: Error = cloud_warmup.GetStatus()
	cloud_warmup_ready = status == OK
	if not shows_native_status and status != shown_warmup_status \
			and (status == OK or status == ERR_BUSY) and cloud_warmup.GetTotalCount() > 0:
		shown_warmup_status = status
		opening_cover.show_project_warmup(status == ERR_BUSY)
	return status

func begin_setup(timing_requested: bool) -> void:
	var error := setup.connect(&"Completed", finish_setup, CONNECT_ONE_SHOT)
	if error != OK:
		fail("Cannot bind first-run settings (%s)." % error_string(error))
		return
	var bypass := patrol_scene != PATROL_SCENE or timing_requested or has_meta(SKIP_SETUP_FOR_TEST) \
		or setup.get_parent().has_meta(SKIP_SETUP_FOR_TEST)
	shows_native_status = setup.UseNativeStatus(patrol_scene == PATROL_SCENE)
	opening_cover.show_native_status(shows_native_status)
	var pending: Variant = setup.call(&"Begin", bypass)
	if pending is not bool:
		fail("Cannot initialize first-run settings.")
		return
	setup_pending = pending
	loading.visible = not setup_pending

func finish_setup() -> void:
	setup_pending = false
	loading.show()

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
			if path == loading_path and not scene_progress.is_empty():
				progress_bar.indeterminate = false
				progress_bar.show_percentage = true
				progress_bar.value = clampf(scene_progress[0], 0.0, 1.0)
		ResourceLoader.THREAD_LOAD_LOADED:
			var scene := ResourceLoader.load_threaded_get(path) as PackedScene
			if scene != null:
				return scene
			fail("Expected a packed scene at %s." % path)
		_:
			fail("Failed to load patrol scene %s." % path)
	return null

func prepare_assembly(warmup_status: Error) -> void:
	if cloud_warmup != null:
		if warmup_status == ERR_BUSY:
			show_pipeline_progress()
			return
		cloud_warmup.ActivateCoastalPreparation()
		mark_phase("cloud_warmup_ready")
	# The assembly label needs a drawn frame before installing the scene.
	status_label.text = "UI_STARTUP_ASSEMBLING"
	progress_bar.show_percentage = false
	progress_bar.indeterminate = true
	load_stage = LoadStage.ASSEMBLING

func show_pipeline_progress() -> void:
	load_stage = LoadStage.PREPARING
	var done: int = cloud_warmup.GetCompletedCount()
	var total: int = cloud_warmup.GetTotalCount()
	status_label.text = tr(&"UI_STARTUP_PIPELINES") % [done, total]
	progress_bar.show_percentage = false
	progress_bar.indeterminate = total == 0
	if total > 0:
		progress_bar.value = float(done) / float(total)

func open_ready_patrol() -> void:
	set_process(false)
	var error := open_patrol(patrol_asset)
	if error != OK:
		fail("Cannot open %s (%s)." % [patrol_scene, error_string(error)])

func open_patrol(scene: PackedScene) -> Error:
	if patrol_scene != PATROL_SCENE:
		return get_tree().change_scene_to_packed(scene)
	var assets := instantiate_opening_assets(scene)
	if assets == null:
		return ERR_CANT_CREATE
	var patrol_scene_asset := assets.get_resource(&"Patrol") as PackedScene
	if patrol_scene_asset == null:
		assets.free()
		return ERR_CANT_OPEN
	var patrol := patrol_scene_asset.instantiate()
	if patrol == null:
		assets.free()
		return ERR_CANT_CREATE
	mark_phase("patrol_instantiated")
	patrol.add_child(assets)
	voyage_plan.name = &"OpeningVoyage"
	patrol.add_child(voyage_plan)
	voyage_plan = null
	patrol.set("StreamStationRegions", true)
	patrol.set("EnableEvacuationCampaign", true)
	if opening_audit:
		patrol.set("SuspendOnFocusLoss", false)
	status_label.text = "UI_STARTUP_DRAWING"
	opening_cover.reparent(patrol)
	return handoff_to_patrol(patrol)

func handoff_to_patrol(patrol: Node) -> Error:
	var warmup := cloud_warmup
	cloud_warmup = null
	if is_instance_valid(warmup):
		patrol.tree_exiting.connect(Callable(warmup, &"ReleaseAndFree"), CONNECT_ONE_SHOT)
	var error := get_tree().change_scene_to_node(patrol)
	if error != OK:
		if is_instance_valid(warmup):
			warmup.call(&"ReleaseAndFree")
		patrol.free()
	return error

func instantiate_opening_assets(scene: PackedScene) -> ResourcePreloader:
	var opening := scene.instantiate()
	var assets := opening as ResourcePreloader
	if assets == null:
		if opening != null:
			opening.free()
		return null
	for key in landing_assets:
		assets.add_resource(key, landing_assets[key])
	return assets

func mark_phase(phase: String) -> void:
	if trace_opening:
		print("Startup phase=", phase, " engine_ms=", Time.get_ticks_msec())

func _exit_tree() -> void:
	if is_instance_valid(voyage_plan):
		voyage_plan.free()
	if is_instance_valid(cloud_warmup):
		if cloud_warmup.get_parent() != null:
			cloud_warmup.call(&"ReleaseAndFree")
		else:
			cloud_warmup.free()
		cloud_warmup = null

func fail(message: String) -> void:
	set_process(false)
	push_error(message)
	get_tree().quit(1)
