extends ColorRect

const VOYAGE_REPLAY_ARGUMENT := "voyage-replay"
const VOYAGE_REPLAY_SCENE := "res://tests/voyage_route_replay.tscn"
const OFFSHORE_SWELL_REPLAY_ARGUMENT := "offshore-swell-replay"
const OFFSHORE_SWELL_REPLAY_SCENE := "res://tests/offshore_swell_replay.tscn"
const PATROL_SCENE := "res://game/main.tscn"
const SKIP_SETUP_FOR_TEST := &"skip_first_run_for_test"

enum LoadStage { READING, LOADED, PREPARING }

@export_file("*.tscn") var patrol_scene: String
@onready var status_label: Label = %Status
@onready var progress_bar: ProgressBar = %Progress
@onready var setup: Control = %FirstRun
@onready var loading: Control = %Loading
var progress: Array = []
var load_stage := LoadStage.READING
var setup_pending := false
var preparing: bool:
	get: return load_stage == LoadStage.PREPARING

func _ready() -> void:
	select_destination()
	# Load shared shader includes on one worker while the main thread presents the loading screen.
	var error := ResourceLoader.load_threaded_request(patrol_scene, "PackedScene")
	if error != OK:
		fail("Cannot request %s (%s)." % [patrol_scene, error_string(error)])
		return
	setup.connect(&"Completed", finish_setup)
	var pending: Variant = setup.call(&"Begin", patrol_scene != PATROL_SCENE or has_meta(SKIP_SETUP_FOR_TEST))
	if pending is not bool:
		fail("Cannot initialize first-run settings.")
		return
	setup_pending = pending
	loading.visible = not setup_pending

func select_destination() -> void:
	var arguments := OS.get_cmdline_user_args()
	if not arguments.is_empty() and arguments[0] == OFFSHORE_SWELL_REPLAY_ARGUMENT:
		patrol_scene = OFFSHORE_SWELL_REPLAY_SCENE
	elif arguments.has(VOYAGE_REPLAY_ARGUMENT):
		patrol_scene = VOYAGE_REPLAY_SCENE

func _process(_delta: float) -> void:
	if preparing:
		open_loaded_scene()
		return
	if load_stage == LoadStage.READING:
		poll_patrol_request()
	if load_stage == LoadStage.LOADED and not setup_pending:
		# Present the assembly stage before the scene tree and renderer take the main thread.
		status_label.text = "UI_STARTUP_ASSEMBLING"
		progress_bar.value = progress_bar.max_value
		load_stage = LoadStage.PREPARING

func poll_patrol_request() -> void:
	match ResourceLoader.load_threaded_get_status(patrol_scene, progress):
		ResourceLoader.THREAD_LOAD_IN_PROGRESS:
			progress_bar.value = progress[0]
		ResourceLoader.THREAD_LOAD_LOADED:
			load_stage = LoadStage.LOADED
		_:
			fail("Failed to load patrol scene %s." % patrol_scene)

func finish_setup() -> void:
	setup_pending = false
	loading.show()

func open_loaded_scene() -> void:
	set_process(false)
	var scene: PackedScene = ResourceLoader.load_threaded_get(patrol_scene)
	if scene == null:
		fail("Cannot retrieve %s." % patrol_scene)
		return
	var error := open_patrol(scene)
	if error != OK:
		fail("Cannot open %s (%s)." % [patrol_scene, error_string(error)])

func open_patrol(scene: PackedScene) -> Error:
	if patrol_scene != PATROL_SCENE:
		return get_tree().change_scene_to_packed(scene)
	var patrol := scene.instantiate()
	if patrol == null:
		return ERR_CANT_CREATE
	patrol.set("StreamStationRegions", true)
	var error := get_tree().change_scene_to_node(patrol)
	if error != OK:
		patrol.free()
	return error

func fail(message: String) -> void:
	set_process(false)
	push_error(message)
	get_tree().quit(1)
