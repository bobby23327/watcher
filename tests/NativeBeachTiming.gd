extends "res://tests/BeachSwashReplay.gd"

enum Scene { STATION, PATROL }
const PATROL_SCENE := preload("res://game/main.tscn")
const SDR_CAPTURE := preload("res://tests/SdrReferenceCapture.cs")
const NS_PER_MS := 1000000.0
const US_PER_MS := 1000.0
const PATROL_SEED := 40352

var scene := Scene.STATION
var target: Viewport
var game: Node3D
var expected_msaa := Viewport.MSAA_2X
var viewport_names := {}
var gpu_frames := {}
var stamp_mutex := Mutex.new()

func run() -> void:
	if not configure() or not choose_beach_camera() or not choose_timing_options(): return
	if scene == Scene.PATROL:
		if beach_camera == BeachCamera.OVERLOOK:
			fail("Choose --camera=player or --camera=alongshore for a grounded patrol camera.")
			return
		if not await start_patrol(): return
	else:
		if not await start_at_beach(): return
		target = view
	if not check_native_target(): return
	enable_viewport_timing()
	await draw_frames(8)
	var passed := await measure_clocks()
	if passed and scene == Scene.PATROL and size == Vector2i(1920, 1080):
		passed = SDR_CAPTURE.new().WritePng(root, output + "/patrol.png") == OK
	quit(0 if passed else 1)

func choose_timing_options() -> bool:
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--scene="):
			var name := arg.trim_prefix("--scene=")
			if name not in ["station", "patrol"]:
				return fail("Choose --scene=station or --scene=patrol.")
			scene = Scene.PATROL if name == "patrol" else Scene.STATION
		elif arg.begins_with("--msaa="):
			match arg.trim_prefix("--msaa="):
				"off": expected_msaa = Viewport.MSAA_DISABLED
				"2x": expected_msaa = Viewport.MSAA_2X
				_: return fail("Choose --msaa=off or --msaa=2x.")
	return scene == Scene.PATROL or expected_msaa == Viewport.MSAA_2X or fail("The MSAA comparison requires the patrol scene.")

func start_patrol() -> bool:
	seed(PATROL_SEED)
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.borderless = true
	root.size = TIMING_WARMUP_SIZE
	game = PATROL_SCENE.instantiate()
	if not configure_patrol(game):
		game.free()
		return false
	root.add_child(game)
	if expected_msaa == Viewport.MSAA_DISABLED:
		root.msaa_3d = expected_msaa
	station = game.get_node("WatchStation")
	if station.SetWeather(replay_sea) != OK or station.Clock.SetHour(AFTERNOON_HOUR) != OK:
		return fail("Cannot configure the patrol sea and its time.")
	var player: Node3D = game.get_node("Player")
	player.SetControlled(false)
	player.disable_mode = CollisionObject3D.DISABLE_MODE_KEEP_ACTIVE
	player.process_mode = Node.PROCESS_MODE_DISABLED
	eye = player.get_node("Lens")
	eye.make_current()
	water = station.get_node("Weather/Sea").material_override
	pose(SHOTS[0], 0)
	await draw_frames(warmup_frames)
	var shore := beach_intersection()
	if not shore.is_finite(): return false
	spawn_at_sea(player, shore)
	target = root
	root.size = size
	await draw_frames(TIMING_RESIZE_SETTLE_FRAMES)
	return true

func configure_patrol(_patrol: Node3D) -> bool:
	return true

func spawn_at_sea(player: Node3D, shore: Vector2) -> void:
	place_beach_camera(shore)
	var anchor := Marker3D.new()
	game.add_child(anchor)
	anchor.global_transform = eye.global_transform
	anchor.global_position -= Vector3.UP * PATROL_EYE_HEIGHT_M
	player.process_mode = Node.PROCESS_MODE_INHERIT
	player.SpawnAt(anchor)
	player.SetControlled(true)
	player.set_process_unhandled_input(false)
	anchor.queue_free()
	station.get_node("Submersion").CameraRelocated(eye)

func check_native_target() -> bool:
	var actual := target.get_texture().get_size()
	print("Beach camera ", eye.global_transform, " size=", actual, " scale=", target.scaling_3d_scale,
		" msaa=", target.msaa_3d, " HDR2D=", target.use_hdr_2d, " lens=", eye.compositor != null)
	if actual != Vector2(size) or target.scaling_3d_scale != 1.0 or target.msaa_3d != expected_msaa:
		return fail("A native target with the requested extent and MSAA setting is required.")
	return target.get_camera_3d() == eye or fail("The patrol lens must remain current.")

func enable_viewport_timing() -> void:
	var nodes := root.find_children("*", "SubViewport", true, false)
	nodes.append(root)
	for node: Viewport in nodes:
		var rid := node.get_viewport_rid()
		viewport_names[str(rid.get_id())] = str(node.get_path())
		RenderingServer.viewport_set_measure_render_time(rid, true)

func read_gpu_frame() -> void:
	var rd := RenderingServer.get_rendering_device()
	var frame := rd.get_captured_timestamps_frame()
	stamp_mutex.lock()
	if not gpu_frames.has(frame):
		var begins := {}
		var elapsed := {}
		for i in rd.get_captured_timestamps_count():
			var tag := rd.get_captured_timestamp_name(i)
			if not tag.begins_with("vp_"): continue
			var id := tag.get_slice("_", 2)
			if not viewport_names.has(id): continue
			var ns := rd.get_captured_timestamp_gpu_time(i)
			if tag.begins_with("vp_begin_"): begins[id] = ns
			elif tag.begins_with("vp_end_") and begins.has(id):
				elapsed[viewport_names[id]] = (ns - float(begins[id])) / NS_PER_MS
		gpu_frames[frame] = elapsed
	stamp_mutex.unlock()

func measure_clocks() -> bool:
	var wall := PackedFloat64Array()
	var gpu := PackedFloat64Array()
	var reference := Time.get_ticks_usec()
	for i in shot_frames:
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_usec()
		wall.append((now - reference) / US_PER_MS)
		reference = now
		gpu.append(RenderingServer.viewport_get_measured_render_time_gpu(target.get_viewport_rid()))
		RenderingServer.call_on_render_thread(read_gpu_frame)
	await draw_frames(2)
	stamp_mutex.lock()
	var active := gpu_frames.duplicate(true)
	stamp_mutex.unlock()
	if gpu.has(0.0) or active.size() < shot_frames - 2: return fail("Incomplete GPU frame capture.")
	var report := {"extent": str(size), "msaa": target.msaa_3d, "scene": Scene.keys()[scene], "camera": BeachCamera.keys()[beach_camera],
		"observed": str(target.get_path()), "wall_ms": Array(wall), "gpu_ms": Array(gpu), "viewport_gpu_ms": active,
		"video_memory_bytes": RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_VIDEO_MEM_USED)}
	var file := FileAccess.open(output + "/native-beach-timing.json", FileAccess.WRITE)
	if file == null: return fail("Cannot write native beach timings.")
	file.store_string(JSON.stringify(report))
	print("Native beach frame wall P50/P95 ", percentile(wall, 0.5), " / ", percentile(wall, 0.95),
		" ms, observed viewport GPU P50/P95 ", percentile(gpu, 0.5), " / ", percentile(gpu, 0.95), " ms")
	return true
