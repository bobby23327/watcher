extends SceneTree

const Walk := preload("res://prototypes/twin_review/qa/walk.gd")
const Sail := preload("res://prototypes/twin_review/qa/sail.gd")
const CameraReview := preload("res://prototypes/twin_review/qa/camera_review.gd")
const CANDIDATES := ["blades", "window", "fold"]
const MODES := ["walk", "boat", "capture", "film"]
const OUTPUT := "res://.godot/twin-review"
const MAX_TEST_SECONDS := 900.0
const SETTLE_STEPS := 30
const MIN_AUDIO_DRAIN_SECONDS := 0.20

var candidate: String
var mode: String

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	if not read_arguments(): return
	var directory := ProjectSettings.globalize_path(OUTPUT.path_join(candidate))
	if mode == "film" and CameraReview.invalidate_film(directory) != OK:
		fail("Could not invalidate the previous film in " + directory)
		return
	create_timer(MAX_TEST_SECONDS).timeout.connect(timed_out)
	root.hdr_output_requested = false
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	var scene := load("res://prototypes/twin_review/%s.tscn" % candidate) as PackedScene
	if scene == null:
		fail("Missing candidate scene: " + candidate)
		return
	var island := scene.instantiate() as Node3D
	root.add_child(island)
	for step in SETTLE_STEPS: await physics_frame
	var patrol := island.get_node_or_null("Patrol")
	if patrol == null or not island.get("layout") is Dictionary:
		fail("Expected assembled layout and Patrol.")
		return
	var passed := await inspect(island, patrol, directory)
	await release_scene(island)
	print("TWIN_REVIEW %s %s %s" % [candidate, mode, "PASS" if passed else "FAIL"])
	quit(0 if passed else 1)

func inspect(island: Node3D, patrol: Node, directory: String) -> bool:
	var layout: Dictionary = island.get("layout")
	var player := patrol.get_node("Player") as CharacterBody3D
	if mode == "walk":
		return await Walk.new().traverse(self, player, layout.route)
	if mode == "boat":
		return await Sail.new().round_trip(self, patrol, layout)
	if DisplayServer.get_name() == "headless":
		return fail("Use a graphical rendering driver for capture and film.")
	if DirAccess.make_dir_recursive_absolute(directory) != OK:
		return fail("Could not create " + directory)
	var director := CameraReview.new()
	director.prepare(island, directory)
	if mode == "capture": return await director.contacts(layout)
	if not director.prepare_film(layout): return false
	if not await Walk.new().traverse(self, player, layout.route, director): return false
	var error := director.publish_film()
	if error != OK: return fail("Cannot publish film manifest: " + error_string(error))
	print("FILM frames=%d fps=%d" % [director.frame_count, CameraReview.FILM_FPS])
	return true

func read_arguments() -> bool:
	var args := OS.get_cmdline_user_args()
	if args.size() != 2 or args[0] not in CANDIDATES or args[1] not in MODES:
		return fail("Expected -- (blades|window|fold) (walk|boat|capture|film)")
	candidate = args[0]
	mode = args[1]
	return true

func timed_out() -> void:
	fail("Review exceeded %.0f simulated seconds." % MAX_TEST_SECONDS)

func release_scene(island: Node3D) -> void:
	island.queue_free()
	await process_frame
	# The mixer releases stopped playback on its own wall clock even during fixed-FPS replays.
	var drain_seconds := maxf(MIN_AUDIO_DRAIN_SECONDS, AudioServer.get_output_latency() * 2.0)
	var deadline := Time.get_ticks_msec() + ceili(drain_seconds * 1000.0)
	while Time.get_ticks_msec() < deadline:
		OS.delay_msec(1)
		await process_frame

func fail(message: String) -> bool:
	push_error(message)
	quit(1)
	return false
