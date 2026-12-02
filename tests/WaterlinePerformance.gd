extends SceneTree

const STEP := 1.0 / 60.0
const BAY := Vector2(-24, 45)
const REFERENCE_SIZE := Vector2i(1280, 720)
const NATIVE_SIZE := Vector2i(2560, 1440)
const STARTUP := "res://game/startup.tscn"
const PATROL := "res://game/main.tscn"
const STANDBY_SIZE := Vector2i(2, 2)
const STARTUP_TIMEOUT_MS := 300_000
const DRY_SETTLE_FRAMES := 8
const NATIVE_TRANSITION_FRAME_LIMIT := 240
const DRY_DEPTH_METERS := -2.0
const PREPARE_DEPTH_METERS := -1.0
const WET_DEPTH_METERS := 0.25
const DIVE_DEPTH_METERS := 1.3
const NATIVE_TRANSITION := "native transition"
enum Motion { STILL, TURN, CROSSINGS }

var game: Node
var eye: Camera3D
var water: Node
var capture: SubViewport
var full_capture: SubViewport
var sea: Node
var live_sea: bool
var samples: FileAccess

func _initialize() -> void:
	call_deferred("run")

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("Waterline timing requires a graphics device.")
		quit(1)
		return
	if not open_samples(): return
	var cold_entry := OS.get_cmdline_user_args().has("--cold-entry")
	if cold_entry:
		root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
		configure_target()
		if not await open_patrol(): return
	set_up()
	if not await settle(cold_entry): return
	if cold_entry:
		if not await measure_cold_entry(): return
	else:
		await measure_reference()
	if samples != null: samples.close()
	game.queue_free()
	await game.tree_exited
	await process_frame
	quit()

func settle(cold_entry: bool) -> bool:
	if cold_entry:
		if full_capture == null or not parked(capture) or not parked(full_capture):
			return fail("A cold entry must start from a dry landing with both waterline targets parked.")
		pose(DRY_DEPTH_METERS, 0.0)
	for frame in DRY_SETTLE_FRAMES: await RenderingServer.frame_post_draw
	var size := Vector2i(root.get_texture().get_size())
	if native_1440() and size != NATIVE_SIZE:
		return fail("Expected native waterline target %s, got %s." % [NATIVE_SIZE, size])
	print("GPU ", RenderingServer.get_video_adapter_name(), ", target ", size,
			", 3D scale ", root.scaling_3d_scale, ", MSAA ", root.msaa_3d)
	return true

func measure_reference() -> void:
	await measure("air", -1.2, 36, 24)
	await measure("first entry", 1.3, 12, 0)
	await measure("half wet", 0.0, 54, 8)
	await measure("submerged", 1.3, 60, 10)
	await measure("turning underwater", 1.3, 72, 8, Motion.TURN)
	await measure("surfacing", -1.2, 48, 0)
	await measure("repeated crossings", 0.0, 144, 0, Motion.CROSSINGS)
	await measure("air after swim", -1.2, 36, 16)

func open_patrol() -> bool:
	var error := change_scene_to_file(STARTUP)
	if error != OK: return fail("Cannot open the formal patrol startup: %s." % error_string(error))
	var deadline := Time.get_ticks_msec() + STARTUP_TIMEOUT_MS
	while Time.get_ticks_msec() < deadline:
		if current_scene != null and current_scene.scene_file_path == PATROL and current_scene.OpeningComplete:
			game = current_scene
			return true
		await process_frame
	return fail("The formal patrol did not complete its opening.")

func open_samples() -> bool:
	for argument in OS.get_cmdline_user_args():
		if not argument.begins_with("--samples="): continue
		samples = FileAccess.open(argument.trim_prefix("--samples="), FileAccess.WRITE)
		if samples == null:
			push_error("Cannot open waterline samples: %s." % error_string(FileAccess.get_open_error()))
			quit(1)
			return false
		samples.store_csv_line(PackedStringArray(["stage", "frame", "unix_ms", "wall_ms", "depth_m",
				"angle_rad", "root_gpu_ms", "split_gpu_ms", "full_gpu_ms", "render_video_bytes",
				"render_texture_bytes", "render_buffer_bytes", "nodes", "draw_calls", "primitives"]))
		break
	return true

func set_up() -> void:
	var direct := game == null
	if direct:
		game = load(PATROL).instantiate()
		root.add_child(game)
	live_sea = OS.get_cmdline_user_args().has("--live-sea")
	if live_sea:
		game.get_node("Player").process_mode = Node.PROCESS_MODE_DISABLED
	else:
		# Fix the wave between runs to isolate the cost of drawing the same coastline.
		game.process_mode = Node.PROCESS_MODE_DISABLED
	eye = game.get_node("Player/Lens")
	eye.make_current()
	water = game.get_node("WatchStation/Submersion")
	sea = game.get_node("WatchStation/Weather/Sea")
	capture = water.get_node("WaterlineView/Capture")
	full_capture = water.get_node_or_null("WaterlineView/FullCapture")
	if direct: configure_target()
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	Engine.max_fps = 0
	for target: Viewport in [root, capture]:
		RenderingServer.viewport_set_measure_render_time(target.get_viewport_rid(), true)
	if full_capture != null:
		RenderingServer.viewport_set_measure_render_time(full_capture.get_viewport_rid(), true)

func configure_target() -> void:
	if OS.get_cmdline_user_args().has("--reference") or native_1440():
		root.mode = Window.MODE_WINDOWED
		if native_1440():
			root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
		root.size = NATIVE_SIZE if native_1440() else REFERENCE_SIZE
		root.scaling_3d_scale = 1.0
		root.msaa_3d = Viewport.MSAA_2X

func native_1440() -> bool:
	return OS.get_cmdline_user_args().has("--native-1440")

func pose(depth: float, angle: float) -> void:
	var origin := Vector3(BAY.x, sea.SampleHeight(BAY) - depth, BAY.y)
	var forward := Vector3(0.4, 0.12, -1).normalized().rotated(Vector3.UP, angle)
	eye.look_at_from_position(origin, origin + forward)
	if not live_sea:
		water._process(STEP)

func measure_cold_entry() -> bool:
	var waterline := capture.get_parent() as CanvasLayer
	await record_entry_frame("dry", DRY_DEPTH_METERS)
	if waterline.visible or water.IsSubmerged or not parked(capture) or not parked(full_capture):
		return fail("The initial dry frame must leave both waterline targets parked.")
	await record_entry_frame("first dry band", PREPARE_DEPTH_METERS)
	if waterline.visible or water.IsSubmerged or capture.size == STANDBY_SIZE or draw_calls(capture) == 0 or not parked(full_capture):
		return fail("The first dry band must draw the capped target while the lens stays dry.")
	var prepared_size := capture.size
	await record_entry_frame("first wet", WET_DEPTH_METERS)
	if not waterline.visible or not water.IsSubmerged or capture.size != prepared_size or draw_calls(capture) == 0:
		return fail("The first wet frame must show the prepared capped target.")
	if capture.render_target_update_mode != SubViewport.UPDATE_ALWAYS or not parked(full_capture):
		return fail("The first wet frame must keep the native target parked.")
	return await measure_first_native(waterline)

func measure_first_native(waterline: CanvasLayer) -> bool:
	for frame in NATIVE_TRANSITION_FRAME_LIMIT:
		if not await record_entry_frame(NATIVE_TRANSITION, DIVE_DEPTH_METERS, frame): continue
		var expected := Vector2i((root.get_texture().get_size() * root.scaling_3d_scale).floor())
		if not waterline.visible or not water.IsSubmerged or full_capture.size != expected or draw_calls(full_capture) == 0:
			return fail("The first native frame must render the submerged view at the root's 3D size.")
		if full_capture.msaa_3d != root.msaa_3d or capture.render_target_update_mode != SubViewport.UPDATE_DISABLED:
			return fail("The first native frame must inherit MSAA and park the capped view.")
		return true
	return fail("The stable dive did not produce a native waterline frame.")

func record_entry_frame(stage: String, depth: float, frame: int = 0) -> bool:
	var before := pipeline_counts()
	var started := Time.get_ticks_usec()
	pose(depth, 0.0)
	await RenderingServer.frame_post_draw
	var wall_ms := (Time.get_ticks_usec() - started) / 1000.0
	var native := full_capture.render_target_update_mode == SubViewport.UPDATE_ALWAYS
	var label := "first native" if stage == NATIVE_TRANSITION and native else stage
	var pipelines := pipeline_counts() - before
	print("Waterline cold stage=", label, " frame=", frame, " wall_ms=", snappedf(wall_ms, 0.01),
		" new_canvas=", pipelines.x, " new_surface=", pipelines.y, " new_draw=", pipelines.z, " new_specialization=", pipelines.w,
		" split_draws=", draw_calls(capture), " native_draws=", draw_calls(full_capture))
	if samples != null:
		var split := capture.render_target_update_mode != SubViewport.UPDATE_DISABLED
		store_sample(label, frame, depth, 0.0, Vector4(wall_ms, gpu_ms(root), gpu_ms(capture) if split else 0, gpu_ms(full_capture) if native else 0))
	return native

func parked(view: SubViewport) -> bool:
	return view.size == STANDBY_SIZE and view.render_target_update_mode == SubViewport.UPDATE_DISABLED

func draw_calls(view: Viewport) -> int:
	return RenderingServer.viewport_get_render_info(view.get_viewport_rid(),
		RenderingServer.VIEWPORT_RENDER_INFO_TYPE_VISIBLE, RenderingServer.VIEWPORT_RENDER_INFO_DRAW_CALLS_IN_FRAME)

func gpu_ms(view: Viewport) -> float:
	return RenderingServer.viewport_get_measured_render_time_gpu(view.get_viewport_rid())

func pipeline_counts() -> Vector4i:
	return Vector4i(Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_CANVAS),
		Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE), Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW),
		Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SPECIALIZATION))

func fail(message: String) -> bool:
	push_error(message)
	quit(1)
	return false

func measure(stage: String, depth: float, count: int, warmup: int, motion: Motion = Motion.STILL) -> void:
	var wall: Array[float] = []
	var air_gpu: Array[float] = []
	var water_gpu: Array[float] = []
	var full_gpu: Array[float] = []
	var previous := Time.get_ticks_usec()
	for frame in count + warmup:
		var immersion := -1.2 * cos(TAU * frame / 36.0) if motion == Motion.CROSSINGS else depth
		var angle := 0.6 * sin(frame / 12.0) if motion == Motion.TURN else 0.0
		pose(immersion, angle)
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_usec()
		if frame >= warmup:
			wall.append((now - previous) / 1000.0)
			air_gpu.append(RenderingServer.viewport_get_measured_render_time_gpu(root.get_viewport_rid()))
			var active := capture.render_target_update_mode != SubViewport.UPDATE_DISABLED
			water_gpu.append(RenderingServer.viewport_get_measured_render_time_gpu(capture.get_viewport_rid()) if active else 0.0)
			var full := full_capture != null and full_capture.render_target_update_mode != SubViewport.UPDATE_DISABLED
			full_gpu.append(RenderingServer.viewport_get_measured_render_time_gpu(full_capture.get_viewport_rid()) if full else 0.0)
			if samples != null:
				store_sample(stage, frame - warmup, immersion, angle,
						Vector4(wall.back(), air_gpu.back(), water_gpu.back(), full_gpu.back()))
		previous = now
	var first := wall[0]
	print(stage, ": first ", snappedf(first, 0.01), " ms, median/P95/max ms ", percentiles(wall),
			", main GPU ", percentiles(air_gpu), ", split GPU ", percentiles(water_gpu), ", full GPU ", percentiles(full_gpu),
			", split target ", capture.size, ", full target ", full_capture.size if full_capture != null else Vector2i.ZERO)

func store_sample(stage: String, frame: int, depth: float, angle: float, timing: Vector4) -> void:
	var unix_ms := int(Time.get_unix_time_from_system() * 1000.0)
	var video := int(Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED))
	var textures := int(Performance.get_monitor(Performance.RENDER_TEXTURE_MEM_USED))
	var buffers := int(Performance.get_monitor(Performance.RENDER_BUFFER_MEM_USED))
	var draws := int(Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME))
	var primitives := int(Performance.get_monitor(Performance.RENDER_TOTAL_PRIMITIVES_IN_FRAME))
	samples.store_csv_line(PackedStringArray([stage, str(frame), str(unix_ms), "%.3f" % timing.x,
			"%.5f" % depth, "%.5f" % angle, "%.3f" % timing.y, "%.3f" % timing.z, "%.3f" % timing.w,
			str(video), str(textures), str(buffers), str(get_node_count()), str(draws), str(primitives)]))

func percentiles(samples: Array[float]) -> Vector3:
	samples.sort()
	return Vector3(samples[samples.size() / 2], samples[floori((samples.size() - 1) * 0.95)],
			samples.back()).snapped(Vector3.ONE * 0.01)
