extends CanvasLayer

enum Stage { LOADING_RESOURCES, ASSEMBLING_SCENE, PREPARING_FIRST_FRAME, DRAWING_AUXILIARY_VIEWS }

const ComputePreparation = preload("res://game/StartupComputePreparation.cs")
const VOYAGE_REPLAY_ARGUMENT := "voyage-replay"
const VOYAGE_REPLAY_SCENE := "res://tests/voyage_route_replay.tscn"
const OFFSHORE_SWELL_REPLAY_ARGUMENT := "offshore-swell-replay"
const OFFSHORE_SWELL_REPLAY_SCENE := "res://tests/offshore_swell_replay.tscn"
const PATROL_SCENE := "res://game/main.tscn"
const MILLISECONDS_PER_SECOND := 1000
const SECONDS_PER_MINUTE := 60

@export_file("*.tscn") var patrol_scene: String

@onready var _status: Label = %Status
@onready var _elapsed: Label = %Elapsed
@onready var _progress_bar: ProgressBar = %Progress

var stage := Stage.LOADING_RESOURCES
var _resource_progress: Array = []
var _started_at_ms: int
var _elapsed_seconds := 0
var _pending_scene: Node
var _compute
var _transferring_to_patrol := false

func _ready() -> void:
	_started_at_ms = Time.get_ticks_msec()
	patrol_scene = _select_scene(OS.get_cmdline_user_args())
	if patrol_scene == PATROL_SCENE:
		_begin_compute_preparation()
	# One worker avoids duplicate loads of shared shader includes and station resources.
	var error := ResourceLoader.load_threaded_request(patrol_scene, "PackedScene")
	if error != OK:
		_fail(get_tree(), "Cannot request %s (%s)." % [patrol_scene, error_string(error)])

func _begin_compute_preparation() -> void:
	# Snapshot cloud includes before the scene resource loader can read them on its worker.
	_compute = ComputePreparation.new()
	if not _compute.Begin():
		_close_compute()

func _select_scene(arguments: PackedStringArray) -> String:
	if not arguments.is_empty() and arguments[0] == OFFSHORE_SWELL_REPLAY_ARGUMENT:
		return OFFSHORE_SWELL_REPLAY_SCENE
	if arguments.has(VOYAGE_REPLAY_ARGUMENT):
		return VOYAGE_REPLAY_SCENE
	return patrol_scene

func _process(_delta: float) -> void:
	_update_elapsed()
	if stage == Stage.LOADING_RESOURCES:
		_poll_resource_load()

func _poll_resource_load() -> void:
	var status := ResourceLoader.load_threaded_get_status(patrol_scene, _resource_progress)
	match status:
		ResourceLoader.THREAD_LOAD_IN_PROGRESS:
			_show_resource_progress()
		ResourceLoader.THREAD_LOAD_LOADED:
			_assemble_scene()
		_:
			_fail(get_tree(), "Failed to load %s (thread status %s)." % [patrol_scene, status])

func _show_resource_progress() -> void:
	var fraction := clampf(_resource_progress[0], 0.0, 1.0)
	if fraction <= _progress_bar.value:
		return
	_progress_bar.value = fraction
	_progress_bar.indeterminate = false
	_status.text = "正在读取场景资源… %d%%" % floori(fraction * 100.0)

@warning_ignore("integer_division")
func _update_elapsed() -> void:
	var seconds := (Time.get_ticks_msec() - _started_at_ms) / MILLISECONDS_PER_SECOND
	if seconds == _elapsed_seconds:
		return
	_elapsed_seconds = seconds
	_elapsed.text = "%02d:%02d" % [seconds / SECONDS_PER_MINUTE, seconds % SECONDS_PER_MINUTE]

func _assemble_scene() -> void:
	stage = Stage.ASSEMBLING_SCENE
	_status.text = "正在装配场景…"
	_progress_bar.indeterminate = true
	# Retain the packed scene while the worker prepares the pipelines that its nodes will claim.
	var scene := ResourceLoader.load_threaded_get(patrol_scene) as PackedScene
	if scene == null or not scene.can_instantiate():
		_fail(get_tree(), "Cannot instantiate %s." % patrol_scene)
		return
	await get_tree().process_frame
	if _compute != null and not await _wait_for_compute():
		return
	_pending_scene = scene.instantiate()
	if _pending_scene == null:
		_fail(get_tree(), "Cannot instantiate %s." % patrol_scene)
		return
	if patrol_scene == PATROL_SCENE:
		_pending_scene.set("StreamStationRegions", true)
	stage = Stage.PREPARING_FIRST_FRAME
	_status.text = "正在准备首帧画面…"
	_update_elapsed()
	await get_tree().process_frame
	_enter_scene()

func _wait_for_compute() -> bool:
	var total: int = _compute.TotalCount()
	var done := -1
	var status: Error = _compute.Status()
	while status == ERR_BUSY:
		var completed: int = _compute.CompletedCount()
		if completed != done:
			done = completed
			_status.text = "正在准备岸浪和云层管线… %d/%d" % [done, total]
		await get_tree().process_frame
		status = _compute.Status()
	if status != OK:
		_fail(get_tree(), "Cannot prepare patrol compute pipelines (%s)." % error_string(status))
		return false
	_compute.Activate()
	_status.text = "正在装配场景…"
	await get_tree().process_frame
	return true

func _enter_scene() -> void:
	var tree := get_tree()
	var scene := _pending_scene
	_pending_scene = null
	# The incoming scene keeps the loading canvas alive across the scene change.
	_transferring_to_patrol = true
	reparent(scene)
	_transferring_to_patrol = false
	var error := tree.change_scene_to_node(scene)
	if error != OK:
		_close_compute()
		_fail(tree, "Cannot open %s (%s)." % [patrol_scene, error_string(error)])
		scene.queue_free()
		return
	await tree.scene_changed
	if DisplayServer.get_name() != "headless":
		if patrol_scene == PATROL_SCENE:
			await _draw_patrol(scene, tree)
		else:
			await RenderingServer.frame_post_draw
	queue_free()

func _draw_patrol(scene: Node, tree: SceneTree) -> void:
	stage = Stage.DRAWING_AUXILIARY_VIEWS
	_status.text = "正在准备辅助视口…"
	scene.call("BeginStartupAuxiliaryDraw")
	await RenderingServer.frame_post_draw
	await _next_processed_draw(tree)
	scene.call("BeginStartupSkyDraw")
	await _next_processed_draw(tree)
	scene.call("BeginStartupWaterlineDraw")
	await _next_processed_draw(tree)
	_status.text = "正在准备首帧画面…"
	await _next_processed_draw(tree)
	await tree.process_frame
	stage = Stage.PREPARING_FIRST_FRAME
	scene.call("BeginStartupPatrolDraw")
	await RenderingServer.frame_post_draw
	scene.call("FinishStartupDraw")

func _next_processed_draw(tree: SceneTree) -> void:
	# The viewport owners queue their next capture from their normal process step.
	await tree.process_frame
	await RenderingServer.frame_post_draw

func _exit_tree() -> void:
	if is_instance_valid(_pending_scene):
		_pending_scene.free()
		_pending_scene = null
	if not _transferring_to_patrol:
		_close_compute()

func _close_compute() -> void:
	if _compute != null:
		_compute.Close()
		_compute = null

func _fail(tree: SceneTree, message: String) -> void:
	set_process(false)
	push_error(message)
	tree.quit(1)
