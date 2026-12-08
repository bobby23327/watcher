extends Node

@onready var tree := get_tree()
@onready var root := tree.root
var open_scene := false
var current_scene: Node:
	get: return tree.current_scene

const PATROL := "res://game/main.tscn"
const RENDER_TRACE_ARGUMENT := "--render-stages"
const NATIVE_TARGET := Vector2i(2560, 1440)
const NATIVE_COLUMNS := "phase,unix_ms,wall_ms,root_gpu_ms,root_render_cpu_ms,render_video_bytes,render_texture_bytes,render_buffer_bytes,nodes,draw_calls,primitives"
const POST_HANDOFF_DRAWS := 2
const REQUIRED_AUXILIARY_DRAWS := 3
const WALK_ACTION := &"survey_right"
const WALK_DISTANCE := 0.015
const INPUT_TIMEOUT_MS := 3000
const HARBOUR_OBSERVATION_MS := 15000
const SUMMIT_STREAM_TIMEOUT_MS := 120000
const AUDIO_DRAIN_SECONDS := 0.6
# This camera makes the same ground patch comparable to the archived puddle runs.
const PORCH_GROUND_FOCUS := Vector3(-5.4, 0.0106, 5.4)
const PORCH_GROUND_EYE_OFFSET := Vector3(0, 1.6, 2.5)
const RENDER_STAGES := [
	CompositorEffect.EFFECT_CALLBACK_TYPE_PRE_OPAQUE,
	CompositorEffect.EFFECT_CALLBACK_TYPE_POST_OPAQUE,
	CompositorEffect.EFFECT_CALLBACK_TYPE_POST_SKY,
	CompositorEffect.EFFECT_CALLBACK_TYPE_PRE_TRANSPARENT,
	CompositorEffect.EFFECT_CALLBACK_TYPE_POST_TRANSPARENT,
]
var entry: String
var trace_render := false
var loading_drawn := false
var assembly_drawn := false
var patrol_process_seen := false
var patrol_render_seen := false
var player_draw_started := 0
var player_draw_reported := false
var player_draw_covered := false
var auxiliary_draws := 0
var previous_playable_draw := 0
var longest_playable_gap := 0
var native_samples := PackedStringArray()
var native_rid: RID
var native_previous_usec := 0
var native_phase := "loading"
var traced_lens: Camera3D
var original_compositor: Compositor
var closing := false

class RenderMarker extends CompositorEffect:
	var boundary: String
	var effect_name: String
	var marked := false

	func _init(stage: EffectCallbackType, label: String, effect_label := "") -> void:
		effect_callback_type = stage
		boundary = label
		effect_name = effect_label

	func _render_callback(stage: int, _data: RenderData) -> void:
		if marked:
			return
		marked = true
		var time := Time.get_ticks_msec()
		if effect_name.is_empty():
			print("Startup compositor_stage=", stage, " boundary=", boundary, " engine_ms=", time)
		else:
			print("Startup compositor_effect=", effect_name, " boundary=", boundary, " engine_ms=", time)

func _ready() -> void:
	measure.call_deferred()

func measure() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("StartupTiming requires a window and Forward+ to measure completed draws.")
		return
	entry = ProjectSettings.get_setting("application/run/main_scene")
	var arguments := OS.get_cmdline_user_args()
	trace_render = arguments.has(RENDER_TRACE_ARGUMENT)
	if arguments.has("--native-1440"):
		begin_native_capture()
	if open_scene and arguments.has("--direct"):
		entry = PATROL
	print("Startup entry=", entry, " engine_ms=", Time.get_ticks_msec(),
		" driver=", RenderingServer.get_current_rendering_driver_name(), " debug=", OS.is_debug_build())
	tree.scene_changed.connect(scene_ready)
	tree.process_frame.connect(patrol_process)
	RenderingServer.frame_pre_draw.connect(patrol_render)
	RenderingServer.frame_pre_draw.connect(begin_player_draw)
	RenderingServer.frame_post_draw.connect(record_draw)
	if open_scene and tree.change_scene_to_file(entry) != OK:
		fail("Cannot open %s." % entry)
		return
	await wait_for_patrol_draw()
	if closing or not report_patrol_draw():
		return
	if not await measure_playable_views(arguments):
		return
	if native_rid.is_valid() and not write_native_capture():
		return
	await finish(0)

func begin_native_capture() -> void:
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.size = NATIVE_TARGET
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	Engine.max_fps = 0
	native_rid = root.get_viewport_rid()
	native_samples.append(NATIVE_COLUMNS)
	RenderingServer.viewport_set_measure_render_time(native_rid, true)
	RenderingServer.frame_post_draw.connect(capture_native_draw)

func capture_native_draw() -> void:
	var now := Time.get_ticks_usec()
	var previous := native_previous_usec
	native_previous_usec = now
	if previous == 0:
		return
	native_samples.append("%s,%d,%.3f,%.3f,%.3f,%d,%d,%d,%d,%d,%d" % [
		native_phase, int(Time.get_unix_time_from_system() * 1000.0), (now - previous) / 1000.0,
		RenderingServer.viewport_get_measured_render_time_gpu(native_rid),
		RenderingServer.viewport_get_measured_render_time_cpu(native_rid),
		int(Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED)),
		int(Performance.get_monitor(Performance.RENDER_TEXTURE_MEM_USED)),
		int(Performance.get_monitor(Performance.RENDER_BUFFER_MEM_USED)),
		tree.get_node_count(), int(Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME)),
		int(Performance.get_monitor(Performance.RENDER_TOTAL_PRIMITIVES_IN_FRAME)),
	])

func write_native_capture() -> bool:
	RenderingServer.frame_post_draw.disconnect(capture_native_draw)
	var directory := OS.get_environment("WATCHER_WALL_REPLAY_OUTPUT")
	var path := ("user://" if directory.is_empty() else directory).path_join("opening-frames.csv")
	var file := FileAccess.open(path, FileAccess.WRITE)
	if file == null:
		fail("Cannot write %s (%s)." % [path, error_string(FileAccess.get_open_error())])
		return false
	file.store_string("\n".join(native_samples) + "\n")
	return true

func report_patrol_draw() -> bool:
	if native_rid.is_valid() and not report_native_target():
		return false
	if entry != PATROL and not (loading_drawn and assembly_drawn):
		fail("The loading stages must be visible before entering the patrol.")
		return false
	if entry != PATROL and (auxiliary_draws < REQUIRED_AUXILIARY_DRAWS or not player_draw_covered):
		fail("The auxiliary draws and the first player frame must retain the loading cover.")
		return false
	if patrol_camera() == null:
		fail("The completed patrol frame requires the player's camera.")
		return false
	print("Startup patrol_draw_ms=", Time.get_ticks_msec(),
		" mesh_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_MESH),
		" surface_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE),
		" draw_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW))
	return true

func report_native_target() -> bool:
	var size := Vector2i(root.get_texture().get_size())
	if size != NATIVE_TARGET or root.scaling_3d_scale != 1.0 or root.msaa_3d != Viewport.MSAA_2X:
		fail("Expected native 1440p and 2× MSAA. Got %s, scale %.2f, MSAA %d." % [
			size, root.scaling_3d_scale, root.msaa_3d,
		])
		return false
	print("Startup native_target=", size, " scale=", root.scaling_3d_scale, " msaa=", root.msaa_3d,
		" hdr2d=", root.use_hdr_2d)
	return true

func measure_playable_views(arguments: PackedStringArray) -> bool:
	native_phase = "input"
	if arguments.has("--check-control") and not await measure_control_response():
		return false
	if trace_render:
		await measure_handoff_draws()
	if arguments.has("--observe-harbour"):
		native_phase = "harbour"
		await observe_harbour_draws()
	native_phase = "lighthouse_views"
	if arguments.has("--first-lighthouse-looks") and not await measure_first_lighthouse_looks():
		return false
	print("Startup playable_longest_draw_gap_ms=", longest_playable_gap)
	return true

func observe_harbour_draws() -> void:
	var start := Time.get_ticks_msec()
	var now := start
	var draws := 0
	var longest_gap := 0
	var pipelines := Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW)
	while now - start < HARBOUR_OBSERVATION_MS:
		var previous := now
		await RenderingServer.frame_post_draw
		now = Time.get_ticks_msec()
		longest_gap = maxi(longest_gap, now - previous)
		draws += 1
	print("Startup harbour_observation_ms=", now - start, " draws=", draws,
		" longest_draw_gap_ms=", longest_gap,
		" new_draw=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW) - pipelines)

func begin_player_draw() -> void:
	if player_draw_reported or current_scene == null or current_scene.scene_file_path != PATROL:
		return
	if not root.disable_3d and patrol_camera() != null:
		player_draw_started = Time.get_ticks_msec()
		var cover := current_scene.get_node_or_null("OpeningCover") as CanvasLayer
		player_draw_covered = cover != null and cover.visible

func record_draw() -> void:
	var now := Time.get_ticks_msec()
	if current_scene != null and current_scene.scene_file_path == PATROL and root.disable_3d:
		auxiliary_draws += 1
	if player_draw_started != 0 and not player_draw_reported:
		player_draw_reported = true
		print("Startup player_draw_ms=", now - player_draw_started, " engine_ms=", now,
			" covered=", player_draw_covered, " auxiliary_draws=", auxiliary_draws)
	if is_patrol_current():
		if previous_playable_draw != 0:
			longest_playable_gap = maxi(longest_playable_gap, now - previous_playable_draw)
		previous_playable_draw = now

func measure_control_response() -> bool:
	var player := current_scene.get_node("Player") as CharacterBody3D
	var origin := player.global_position
	var started := Time.get_ticks_msec()
	Input.action_press(WALK_ACTION)
	while Time.get_ticks_msec() - started < INPUT_TIMEOUT_MS:
		await tree.physics_frame
		var travel := player.global_position - origin
		if player.is_on_floor() and Vector2(travel.x, travel.z).length_squared() >= WALK_DISTANCE * WALK_DISTANCE:
			Input.action_release(WALK_ACTION)
			var moved := Time.get_ticks_msec()
			print("Startup playable_ms=", moved, " input_response_ms=", moved - started)
			return true
	Input.action_release(WALK_ACTION)
	fail("The first completed player view did not accept walking input.")
	return false

func measure_handoff_draws() -> void:
	var previous := Time.get_ticks_msec()
	for frame in range(POST_HANDOFF_DRAWS):
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_msec()
		print("Startup handoff_draw=", frame + 1, " engine_ms=", now, " interval_ms=", now - previous,
			" surface_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE),
			" draw_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW),
			" specialization_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SPECIALIZATION))
		previous = now

func measure_first_lighthouse_looks() -> bool:
	var station := current_scene.get_node("WatchStation")
	var tower := station.get_node_or_null("LighthouseSite") as Node3D
	var shell := tower if tower != null else station.get_node_or_null("LighthouseLandmark") as Node3D
	if shell == null:
		fail("The first quay view has no lighthouse silhouette.")
		return false
	var lens := patrol_camera()
	var camera := lens.duplicate(0) as Camera3D
	camera.current = false
	current_scene.add_child(camera)
	camera.make_current()
	await measure_first_view(camera, "tower_from_quay", lens.global_position, shell.to_global(Vector3(0, 12, 0)))
	tower = await wait_for_summit(station)
	var valid := tower != null and not tower.has_node("PorchPuddle")
	if valid:
		await measure_porch_ground(camera, tower)
	else:
		fail("The opening audit requires the streamed lighthouse with its porch ground clear of standing water.")
	lens.make_current()
	camera.queue_free()
	return valid

func wait_for_summit(station: Node) -> Node3D:
	var deadline := Time.get_ticks_msec() + SUMMIT_STREAM_TIMEOUT_MS
	var tower := station.get_node_or_null("LighthouseSite") as Node3D
	if tower == null:
		station.call("RequestFacility", "LighthouseSite")
	while tower == null and Time.get_ticks_msec() < deadline:
		await tree.process_frame
		tower = station.get_node_or_null("LighthouseSite") as Node3D
	return tower

func measure_porch_ground(camera: Camera3D, tower: Node3D) -> void:
	var center := tower.to_global(PORCH_GROUND_FOCUS)
	var previous_pause := tree.paused
	tree.paused = true
	await measure_first_view(camera, "porch_ground", center + PORCH_GROUND_EYE_OFFSET, center)
	tree.paused = previous_pause

func measure_first_view(camera: Camera3D, label: String, eye: Vector3, target: Vector3) -> void:
	var started := Time.get_ticks_msec()
	var surface := Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE)
	var draw := Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW)
	camera.look_at_from_position(eye, target)
	await tree.process_frame
	await RenderingServer.frame_post_draw
	print("Startup first_look=", label, " interval_ms=", Time.get_ticks_msec() - started,
		" new_surface=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE) - surface,
		" new_draw=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW) - draw)

func wait_for_patrol_draw() -> void:
	while not closing:
		await RenderingServer.frame_post_draw
		if closing or current_scene == null:
			continue
		if is_patrol_current():
			return
		if current_scene.scene_file_path == PATROL:
			continue
		if not loading_drawn:
			print("Startup loading_draw_ms=", Time.get_ticks_msec())
			loading_drawn = true
		if current_scene.preparing and not assembly_drawn:
			print("Startup assembly_draw_ms=", Time.get_ticks_msec())
			assembly_drawn = true

func scene_ready() -> void:
	if current_scene == null or current_scene.scene_file_path != PATROL:
		return
	print("Startup patrol_ready_ms=", Time.get_ticks_msec())
	if trace_render:
		install_render_markers(patrol_camera())

func patrol_camera() -> Camera3D:
	var camera := root.get_camera_3d()
	if camera != null and camera.name == &"Lens" and current_scene.is_ancestor_of(camera):
		return camera
	return null

func install_render_markers(lens: Camera3D) -> void:
	if lens == null or lens.compositor == null:
		fail("Startup render-stage timing requires the player's compositor.")
		return
	traced_lens = lens
	original_compositor = lens.compositor
	var effects := trace_post_sky_effects(original_compositor.compositor_effects)
	for stage: CompositorEffect.EffectCallbackType in RENDER_STAGES:
		effects.push_front(RenderMarker.new(stage, "begin"))
		effects.push_back(RenderMarker.new(stage, "end"))
	var traced_compositor := Compositor.new()
	traced_compositor.compositor_effects = effects
	lens.compositor = traced_compositor

func trace_post_sky_effects(original: Array[CompositorEffect]) -> Array[CompositorEffect]:
	var traced: Array[CompositorEffect] = []
	const POST_SKY := CompositorEffect.EFFECT_CALLBACK_TYPE_POST_SKY
	for effect in original:
		if effect == null or not effect.enabled or effect.effect_callback_type != POST_SKY:
			traced.push_back(effect)
			continue
		var script: Script = effect.get_script()
		var label := effect.get_class() if script == null else script.resource_path.get_file().get_basename()
		traced.push_back(RenderMarker.new(POST_SKY, "begin", label))
		traced.push_back(effect)
		traced.push_back(RenderMarker.new(POST_SKY, "end", label))
	return traced

func patrol_process() -> void:
	if patrol_process_seen or not is_patrol_current():
		return
	patrol_process_seen = true
	print("Startup patrol_process_ms=", Time.get_ticks_msec())

func patrol_render() -> void:
	if patrol_render_seen or not is_patrol_current():
		return
	patrol_render_seen = true
	print("Startup patrol_pre_draw_ms=", Time.get_ticks_msec())

func is_patrol_current() -> bool:
	return current_scene != null and current_scene.scene_file_path == PATROL and current_scene.OpeningComplete

func finish(exit_code: int) -> void:
	if closing:
		return
	closing = true
	# Change the compositor and release the scene after the draw signal has returned.
	await tree.process_frame
	disconnect_probe_signals()
	if is_instance_valid(traced_lens):
		traced_lens.compositor = original_compositor
	traced_lens = null
	original_compositor = null
	if is_instance_valid(current_scene):
		await release_patrol(current_scene)
	print("Startup teardown_complete_ms=", Time.get_ticks_msec(), " exit_code=", exit_code)
	tree.quit(exit_code)

func disconnect_probe_signals() -> void:
	if tree.scene_changed.is_connected(scene_ready):
		tree.scene_changed.disconnect(scene_ready)
	if tree.process_frame.is_connected(patrol_process):
		tree.process_frame.disconnect(patrol_process)
	if RenderingServer.frame_pre_draw.is_connected(patrol_render):
		RenderingServer.frame_pre_draw.disconnect(patrol_render)
	if RenderingServer.frame_pre_draw.is_connected(begin_player_draw):
		RenderingServer.frame_pre_draw.disconnect(begin_player_draw)
	if RenderingServer.frame_post_draw.is_connected(record_draw):
		RenderingServer.frame_post_draw.disconnect(record_draw)
	if RenderingServer.frame_post_draw.is_connected(capture_native_draw):
		RenderingServer.frame_post_draw.disconnect(capture_native_draw)
	if native_rid.is_valid():
		RenderingServer.viewport_set_measure_render_time(native_rid, false)

func release_patrol(game: Node) -> void:
	for type in ["AudioStreamPlayer", "AudioStreamPlayer3D"]:
		for voice in game.find_children("*", type, true, false):
			voice.stop()
	RenderingServer.force_sync()
	game.queue_free()
	await tree.process_frame
	await tree.create_timer(AUDIO_DRAIN_SECONDS, true, false, true).timeout
	RenderingServer.force_sync()

func fail(message: String) -> void:
	push_error(message)
	finish.call_deferred(1)
