extends SceneTree

const STEP := 1.0 / 60.0
const BAY := Vector2(-24, 45)
const REFERENCE_SIZE := Vector2i(1280, 720)
const NATIVE_SIZE := Vector2i(2560, 1440)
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
	set_up()
	for frame in 8: await RenderingServer.frame_post_draw
	if native_1440() and Vector2i(root.get_texture().get_size()) != NATIVE_SIZE:
		push_error("Expected native waterline target %s, got %s." % [NATIVE_SIZE, root.get_texture().get_size()])
		quit(1)
		return
	print("GPU ", RenderingServer.get_video_adapter_name(), ", target ", root.get_texture().get_size(),
			", 3D scale ", root.scaling_3d_scale, ", MSAA ", root.msaa_3d)
	await measure("air", -1.2, 36, 24)
	await measure("first entry", 1.3, 12, 0)
	await measure("half wet", 0.0, 54, 8)
	await measure("submerged", 1.3, 60, 10)
	await measure("turning underwater", 1.3, 72, 8, Motion.TURN)
	await measure("surfacing", -1.2, 48, 0)
	await measure("repeated crossings", 0.0, 144, 0, Motion.CROSSINGS)
	await measure("air after swim", -1.2, 36, 16)
	if samples != null: samples.close()
	game.queue_free()
	await game.tree_exited
	await process_frame
	quit()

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
	game = load("res://game/main.tscn").instantiate()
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
	if OS.get_cmdline_user_args().has("--reference") or native_1440():
		root.mode = Window.MODE_WINDOWED
		if native_1440():
			root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
		root.size = NATIVE_SIZE if native_1440() else REFERENCE_SIZE
		root.scaling_3d_scale = 1.0
		root.msaa_3d = Viewport.MSAA_2X
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	Engine.max_fps = 0
	for target: Viewport in [root, capture]:
		RenderingServer.viewport_set_measure_render_time(target.get_viewport_rid(), true)
	if full_capture != null:
		RenderingServer.viewport_set_measure_render_time(full_capture.get_viewport_rid(), true)

func native_1440() -> bool:
	return OS.get_cmdline_user_args().has("--native-1440")

func pose(depth: float, angle: float) -> void:
	var origin := Vector3(BAY.x, sea.SampleHeight(BAY) - depth, BAY.y)
	var forward := Vector3(0.4, 0.12, -1).normalized().rotated(Vector3.UP, angle)
	eye.look_at_from_position(origin, origin + forward)
	if not live_sea:
		water._process(STEP)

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
