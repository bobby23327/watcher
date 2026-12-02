extends "res://tests/OceanFoamAB.gd"

enum RunMode { PAIRED, CAPTURE, TIMING }
enum Surface { BASELINE, REFRACTION }
enum Comparison { ORIGINAL, DEPTH_BLUR, COPY_CONTROL, OCEAN_OPTICS }

const PATROL := preload("res://game/main.tscn")
const SDR_CAPTURE := preload("res://tests/SdrReferenceCapture.cs")
const SCREEN_TIMING := preload("res://tests/SouthBayScreenTiming.gd")
const BASELINE_REVISION := "dfbc67c"
const OPTICS_BASELINE_REVISION := "74d3cde"
const REPORT_PATH := "res://.godot/south-bay-refraction"
const BLUR_REPORT_PATH := "res://.godot/south-bay-refraction-blur"
const OPTICS_REPORT_PATH := "res://.godot/ocean-optics-ab"
const REFERENCE_SOURCE := REPORT_PATH + "/baseline.gdshader"
const OPTICS_REFERENCE_SOURCE := OPTICS_REPORT_PATH + "/baseline.gdshader"
const REPLAY_SEED := 40352
const DAYLIGHT_HOUR := 10.0
const DOCK_NIGHT_HOUR := 22.0
const DEFAULT_TIMING_FRAMES := 96
const MIN_TIMING_FRAMES := 24
const MIN_TARGET_SIDE := 64
const BAY_TIDE_M := 0.16
const FLOOD_TIDE_M := 0.95
const EBB_TIDE_M := -1.2
const POOL_SETTLE_FRAMES := 6
const STEP_SECONDS := 1.0 / FIXED_FPS
const DEFAULT_EXTENT := Vector2i(1920, 1080)
const MAX_CAPTURE_WALL_DRIFT := 2.0 / 255.0
const MIN_VISIBLE_CHANGE := 8.0 / 255.0
const DIFF_PIXEL_STRIDE := 3
const MATERIAL_WARMUP_FRAMES := 30
const CAMERA_PREWARM_FRAMES := 96
const CAPTURE_SETTLE_FRAMES := 8
const PHASE_WARMUP_FRAMES := 180
const HOME_BERTH_TIMEOUT_FRAMES := 240
const GPU_TIMESTAMP_LATENCY_FRAMES := 4
const STEADY_WATERLINE_REST_FRAMES := 20
const WARMUP_TARGET := Vector2i(320, 180)
const CROSSING_XZ := Vector2(-24.0, 45.0)
const CROSSING_FORWARD := Vector3(0.4, 0.12, -1.0)
const ABOVE_WAVE_M := 0.85
const BELOW_WAVE_M := -1.20
const HALF_WET_SCAN_STEPS := 18
const HALF_WET_SCAN_STEP_M := 0.003
const POOL_WEST_XZ := Vector2(-15.5, 30.5)
const POOL_CAMERA_OFFSET := Vector3(1.9, 1.50, 2.25)
const POOL_AIR_CLEARANCE_M := 0.85
const POOL_LEVEL_TOLERANCE_M := 0.02
const FROZEN_INPUTS := [&"wave_clock", &"fft_sea_field", &"fft_snapshot_timing", &"foam_history", &"u_PoolStateMap"]
const HULL_POSE_INPUT := &"launch_hull_from_world"
const SHALLOWS_SHOT := ["shallows", Vector3(-7.0, 2.0, 34.9), Vector3(-7.5, -0.48, 39.5)]
const REEF_SHOT := ["reef", Vector3(-25.0, 2.65, 39.4), Vector3(-23.0, -0.22, 34.4)]
const HORIZON_SHOT := ["horizon", Vector3(-25.0, 2.65, 39.4), Vector3(-120.0, 1.5, 119.4)]
const OPTICS_SHALLOWS_SHOT := ["shallows", Vector3(-10.5, 2.25, 35.0), Vector3(-10.8, -0.48, 39.5)]
const OPTICS_DAY_SHOTS := [OPTICS_SHALLOWS_SHOT, REEF_SHOT, HORIZON_SHOT]
const DOCK_SHOT := "night-dock"
const DOCK_EYE_OFFSET := Vector3(-2.40, 2.70, -2.60)
const DOCK_FOCUS_OFFSET := Vector3(0.06, 0.32, 0.55)
const TIMING_ORDER := [Surface.BASELINE, Surface.REFRACTION, Surface.REFRACTION, Surface.BASELINE]
const CAPTURE_ORDER := [Surface.BASELINE, Surface.REFRACTION, Surface.BASELINE]

var game: Node3D
var sea_node: MultiMeshInstance3D
var submersion: Node3D
var waterline: CanvasLayer
var sdr := SDR_CAPTURE.new()
var selected_mode := RunMode.PAIRED
var comparison := Comparison.ORIGINAL
var selected_msaa := Viewport.MSAA_2X
var selected_shot := ""
var comparison_dir: String
var results := {}
var stages: RefCounted

func run() -> void:
	if RenderingServer.get_rendering_device() == null or Engine.get_physics_ticks_per_second() != FIXED_FPS:
		fail("South Bay A/B needs Forward+ and a 60 Hz physics clock.")
		return
	if not configure_run() or not read_baseline() or not await start_patrol(): return
	var succeeded := false
	if comparison == Comparison.OCEAN_OPTICS:
		succeeded = await exercise_optics()
	else:
		succeeded = await exercise_shore()
		if succeeded and selected_mode != RunMode.TIMING: succeeded = await exercise_crossings()
	if succeeded: succeeded = write_report()
	await close_patrol()
	quit(0 if succeeded else 1)

func configure_run() -> bool:
	size = DEFAULT_EXTENT
	shot_frames = DEFAULT_TIMING_FRAMES
	for option in OS.get_cmdline_user_args():
		if not configure_option(option): return false
	if size.x < MIN_TARGET_SIDE or size.y < MIN_TARGET_SIDE or shot_frames < MIN_TIMING_FRAMES:
		return fail("Viewport or timing interval too small.")
	if comparison == Comparison.COPY_CONTROL and selected_mode != RunMode.TIMING:
		return fail("The single-level scene copy control only supports timings.")
	if not selected_shot.is_empty() and comparison != Comparison.OCEAN_OPTICS:
		return fail("Choosing one shot requires the ocean optics comparison.")
	var output := REPORT_PATH if comparison == Comparison.ORIGINAL else BLUR_REPORT_PATH
	if comparison == Comparison.OCEAN_OPTICS: output = OPTICS_REPORT_PATH
	var aa := 4 if selected_msaa == Viewport.MSAA_4X else 2
	comparison_dir = "%s/%dx%d-%dx" % [output, size.x, size.y, aa]
	if comparison == Comparison.COPY_CONTROL: comparison_dir = comparison_dir.path_join("copy-control")
	if not selected_shot.is_empty(): comparison_dir = comparison_dir.path_join(selected_shot)
	return DirAccess.make_dir_recursive_absolute(comparison_dir) == OK or fail("Cannot create comparison directory.")

func configure_option(option: String) -> bool:
	var value := option.get_slice("=", 1)
	match option.get_slice("=", 0):
		"--size":
			var x := value.get_slice("x", 0)
			var y := value.get_slice("x", 1)
			if not x.is_valid_int() or not y.is_valid_int(): return fail("Expected --size=WIDTHxHEIGHT.")
			size = Vector2i(x.to_int(), y.to_int())
		"--frames":
			if not value.is_valid_int(): return fail("Expected --frames=COUNT.")
			shot_frames = value.to_int()
		"--mode":
			var mode := ["paired", "capture", "timing"].find(value)
			if mode < 0: return fail("Unknown comparison mode.")
			selected_mode = mode as RunMode
		"--comparison":
			var match_index := ["original", "depth-blur", "copy-control", "ocean-optics"].find(value)
			if match_index < 0: return fail("Unknown refraction comparison.")
			comparison = match_index as Comparison
		"--msaa":
			if value not in ["2x", "4x"]: return fail("Choose --msaa=2x or --msaa=4x.")
			selected_msaa = Viewport.MSAA_4X if value == "4x" else Viewport.MSAA_2X
		"--shot":
			if value not in [SHALLOWS_SHOT[0], REEF_SHOT[0], HORIZON_SHOT[0], DOCK_SHOT]:
				return fail("Choose --shot=shallows, --shot=reef, --shot=horizon or --shot=night-dock.")
			selected_shot = value
		_: return fail("Unknown South Bay A/B option " + option)
	return true

func read_baseline() -> bool:
	if comparison in [Comparison.DEPTH_BLUR, Comparison.COPY_CONTROL]:
		baseline = Shader.new()
		baseline.code = "#define SEA_REFRACTION_LOD_ZERO\n" + SURFACE.code
		return true
	var source := OPTICS_REFERENCE_SOURCE if comparison == Comparison.OCEAN_OPTICS else REFERENCE_SOURCE
	if not FileAccess.file_exists(source):
		return fail("Save %s:world/weather/ocean.gdshader to %s before launching this comparison." % [baseline_revision(), source])
	baseline = Shader.new()
	baseline.code = FileAccess.get_file_as_string(source)
	return baseline.code.begins_with("shader_type spatial;") or fail("Invalid baseline ocean source.")

func baseline_revision() -> String:
	match comparison:
		Comparison.ORIGINAL: return BASELINE_REVISION
		Comparison.OCEAN_OPTICS: return OPTICS_BASELINE_REVISION
		_: return "SEA_REFRACTION_LOD_ZERO"

func start_patrol() -> bool:
	seed(REPLAY_SEED)
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.borderless = true
	root.size = WARMUP_TARGET
	root.scaling_3d_scale = 1.0
	root.msaa_3d = selected_msaa
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	game = PATROL.instantiate()
	if comparison == Comparison.OCEAN_OPTICS:
		game.VoyageSavePath = "user://ocean-optics-ab-voyage.json"
	root.add_child(game)
	station = game.get_node("WatchStation")
	sea_node = station.get_node("Weather/Sea")
	water = sea_node.material_override
	submersion = station.get_node("Submersion")
	waterline = submersion.get_node("WaterlineView")
	var player := game.get_node("Player") as CharacterBody3D
	player.disable_mode = CollisionObject3D.DISABLE_MODE_KEEP_ACTIVE
	player.process_mode = Node.PROCESS_MODE_DISABLED
	eye = player.get_node("Lens")
	eye.make_current()
	if not set_observation_weather(): return false
	print("Warming the South Bay patrol and waiting for a published sea state.")
	await draw_frames(PHASE_WARMUP_FRAMES)
	if comparison == Comparison.OCEAN_OPTICS and not await wait_for_home_berth(): return false
	game.process_mode = Node.PROCESS_MODE_DISABLED
	return await use_native_target()

func set_observation_weather() -> bool:
	var hour := DOCK_NIGHT_HOUR if selected_shot == DOCK_SHOT else DAYLIGHT_HOUR
	if station.SetWeather(ReplaySea.BREEZE) != OK or station.Clock.SetHour(hour) != OK:
		return fail("Could not set the bay weather or observation hour.")
	station.Clock.set_process(false)
	sea_node.SetTideLevel(BAY_TIDE_M)
	if selected_shot == DOCK_SHOT:
		place_dock_camera(game.get_node("Voyage/SurveyBoat/Deck") as Node3D)
	else:
		var shot := OPTICS_SHALLOWS_SHOT if comparison == Comparison.OCEAN_OPTICS else SHALLOWS_SHOT
		place_camera(shot[1], shot[2])
	return true

func wait_for_home_berth() -> bool:
	var streaming := game.get_node("Voyage/Sectors")
	var deck := game.get_node("Voyage/SurveyBoat/Deck") as Node3D
	var berth := Vector2(deck.global_position.x, deck.global_position.z)
	for frame in HOME_BERTH_TIMEOUT_FRAMES:
		if streaming.RequiredReady(berth):
			await draw_frames(CAPTURE_SETTLE_FRAMES)
			return true
		await RenderingServer.frame_post_draw
	return fail("The home berth failed to stream before the fixed ocean optics replay.")

func use_native_target() -> bool:
	if comparison == Comparison.COPY_CONTROL:
		if not select_variant(Surface.BASELINE): return false
		# Both copy controls keep exposure defaults while avoiding DOF's reads of the same buffer's higher levels.
		eye.attributes = CameraAttributesPractical.new()
	if comparison in [Comparison.DEPTH_BLUR, Comparison.COPY_CONTROL] and selected_mode != RunMode.CAPTURE:
		stages = SCREEN_TIMING.new()
		stages.install(eye, root, size, comparison == Comparison.COPY_CONTROL)
	root.size = size
	await draw_frames(MATERIAL_WARMUP_FRAMES)
	if root.get_texture().get_size() != Vector2(size) or root.get_camera_3d() != eye:
		return fail("A native target with the fixed patrol camera is required.")
	if state_key()[0] <= 0.0: return fail("The ocean did not publish a valid wave phase.")
	RenderingServer.viewport_set_measure_render_time(root.get_viewport_rid(), true)
	print("South Bay A/B ", RenderingServer.get_video_adapter_name(), ", target ", size,
		", MSAA ", root.msaa_3d, ", wave clock ", state_key()[0])
	return true

func place_camera(origin: Vector3, focus: Vector3) -> void:
	eye.look_at_from_position(origin, focus)
	eye.reset_physics_interpolation()

func exercise_shore() -> bool:
	if not await exercise_shore_shots([SHALLOWS_SHOT, REEF_SHOT]): return false
	return await exercise_tide_pool()

func exercise_optics() -> bool:
	if not await exercise_shore_shots(OPTICS_DAY_SHOTS): return false
	if not selected_shot.is_empty() and selected_shot != DOCK_SHOT: return true
	return await exercise_dock()

func exercise_shore_shots(shots: Array) -> bool:
	for shot in shots:
		if not selected_shot.is_empty() and selected_shot != shot[0]: continue
		place_camera(shot[1], shot[2])
		submersion.CameraRelocated(eye)
		submersion._process(STEP_SECONDS)
		if not await shore_pair(shot[0]): return false
	return true

func exercise_dock() -> bool:
	var deck := game.get_node("Voyage/SurveyBoat/Deck") as Node3D
	if selected_shot != DOCK_SHOT:
		if station.Clock.SetHour(DOCK_NIGHT_HOUR) != OK:
			return fail("Could not set the dock lighting.")
		game.process_mode = Node.PROCESS_MODE_INHERIT
		place_dock_camera(deck)
		await draw_frames(PHASE_WARMUP_FRAMES)
		game.process_mode = Node.PROCESS_MODE_DISABLED
	# The ocean updates the displayed hull mask in FramePreDraw even while game processing is frozen.
	deck.reset_physics_interpolation()
	place_dock_camera(deck)
	await draw_frames(CAPTURE_SETTLE_FRAMES)
	return await shore_pair(DOCK_SHOT)

func place_dock_camera(deck: Node3D) -> void:
	var berth := deck.global_position
	place_camera(berth + DOCK_EYE_OFFSET, berth + DOCK_FOCUS_OFFSET)
	submersion.CameraRelocated(eye)
	submersion._process(STEP_SECONDS)

func exercise_tide_pool() -> bool:
	var sill := sample_pool_map(&"u_BarrierMap").r
	var target := Vector3(POOL_WEST_XZ.x, sill, POOL_WEST_XZ.y)
	advance_tide(FLOOD_TIDE_M)
	var origin := target + POOL_CAMERA_OFFSET
	var surface_y: float = sea_node.SampleHeight(Vector2(origin.x, origin.z))
	origin.y = maxf(origin.y, surface_y + POOL_AIR_CLEARANCE_M)
	place_camera(origin, target)
	submersion.CameraRelocated(eye)
	submersion._process(STEP_SECONDS)
	if sea_node.WaveEnvelope <= sill or waterline.visible:
		return fail("The flooded sill must be visible from an air-side camera.")
	if not await shore_pair("pool-flooded"): return false
	advance_tide(EBB_TIDE_M)
	submersion._process(STEP_SECONDS)
	if sea_node.WaveEnvelope >= sill or sample_pool_map(&"u_PoolStateMap").r < sill - POOL_LEVEL_TOLERANCE_M:
		return fail("The ebb reference did not retain water behind the pool sill.")
	return (selected_mode == RunMode.TIMING and comparison == Comparison.ORIGINAL) or await shore_pair("pool-retained")

func advance_tide(tide_m: float) -> void:
	sea_node.SetTideLevel(tide_m)
	for step in POOL_SETTLE_FRAMES: sea_node._process(STEP_SECONDS)

func sample_pool_map(uniform_name: StringName) -> Color:
	var bounds: Vector4 = water.get_shader_parameter(&"u_CoastBounds")
	var texture: Texture2D = water.get_shader_parameter(uniform_name)
	var image := texture.get_image()
	var uv := (POOL_WEST_XZ - Vector2(bounds.x, bounds.y)) / Vector2(bounds.z, bounds.w)
	return image.get_pixelv(Vector2i(uv * Vector2(image.get_size())))

func shore_pair(label: String) -> bool:
	var frozen := state_key()
	var pose_before := eye.global_transform
	var row := {"wave_clock": frozen[0], "lens": str(pose_before), "wave_envelope_m": sea_node.WaveEnvelope}
	if comparison == Comparison.OCEAN_OPTICS: row["hour"] = station.Clock.Hour
	results[label] = row
	if selected_mode != RunMode.CAPTURE:
		var windows := await time_pair(label)
		if windows.is_empty(): return false
		row["gpu_windows_ms"] = windows
	if selected_mode != RunMode.TIMING:
		for index in CAPTURE_ORDER.size():
			if not select_variant(CAPTURE_ORDER[index]): return false
			await draw_frames(CAPTURE_SETTLE_FRAMES)
			if not save_capture(label, index): return false
		row["image_difference"] = compare_capture(label)
	return check_frozen_shot(label, frozen, pose_before)

func check_frozen_shot(label: String, frozen: Array, pose_before: Transform3D) -> bool:
	if eye.global_transform != pose_before:
		return fail("The camera moved during the paired render of " + label + ".")
	var current := state_key()
	for index in frozen.size():
		if frozen[index] == current[index]: continue
		var input: StringName = FROZEN_INPUTS[index] if index < FROZEN_INPUTS.size() else HULL_POSE_INPUT
		return fail("The frozen %s changed during the paired render of %s." % [input, label])
	return true

func time_pair(label: String) -> Array:
	if comparison != Comparison.COPY_CONTROL and not await prewarm_camera_materials(): return []
	var windows := []
	for variant_index in TIMING_ORDER:
		if not await select_timing_variant(variant_index): return []
		await draw_frames(MATERIAL_WARMUP_FRAMES)
		var window := await time_window(variant_index)
		if window.is_empty(): return []
		windows.append(window)
		print("%s %s %s n=%d P50=%.3f P95=%.3f ms" % [label, size, window["variant"],
			shot_frames, windows[-1]["p50"], windows[-1]["p95"]])
	return windows

func select_timing_variant(variant: Surface) -> bool:
	if comparison != Comparison.COPY_CONTROL: return select_variant(variant)
	# Resizing invalidates the cached scene buffers before either control measures the same native extent.
	root.size = WARMUP_TARGET
	await draw_frames(2)
	stages.set_copy_only(variant == Surface.BASELINE)
	root.size = size
	return true

func time_window(variant: Surface) -> Dictionary:
	if stages != null: stages.clear()
	var samples := PackedFloat64Array()
	for frame in shot_frames:
		await RenderingServer.frame_post_draw
		var gpu_ms := RenderingServer.viewport_get_measured_render_time_gpu(root.get_viewport_rid())
		if not is_finite(gpu_ms) or gpu_ms <= 0.0:
			fail("The root viewport returned an invalid GPU timestamp.")
			return {}
		samples.append(gpu_ms)
		if stages != null: RenderingServer.call_on_render_thread(stages.collect)
	var label: String = Surface.keys()[variant]
	if comparison == Comparison.COPY_CONTROL:
		label = "SCREEN_COPY_ONLY" if variant == Surface.BASELINE else "SCREEN_WITH_MIPS"
	var window := {"variant": label, "p50": percentile(samples, 0.50),
			"p95": percentile(samples, 0.95), "samples": Array(samples)}
	if stages != null:
		await draw_frames(GPU_TIMESTAMP_LATENCY_FRAMES)
		var captured: Array = stages.samples()
		if captured.size() < shot_frames - GPU_TIMESTAMP_LATENCY_FRAMES:
			fail("Incomplete screen or transparent GPU timestamps. Use --gpu-profile.")
			return {}
		window["screen_and_transparent"] = captured
	return window

func prewarm_camera_materials() -> bool:
	for surface in [Surface.BASELINE, Surface.REFRACTION]:
		if not select_variant(surface): return false
		await draw_frames(CAMERA_PREWARM_FRAMES)
	return true

func select_variant(surface: Surface) -> bool:
	return select_surface(baseline if surface == Surface.BASELINE else SURFACE)

func state_key() -> Array:
	var state := []
	for uniform_name in FROZEN_INPUTS: state.append(water.get_shader_parameter(uniform_name))
	if comparison == Comparison.OCEAN_OPTICS: state.append(water.get_shader_parameter(HULL_POSE_INPUT))
	return state

func exercise_crossings() -> bool:
	advance_tide(BAY_TIDE_M)
	var frozen := state_key()
	var half_height := find_half_wet_height()
	if not is_finite(half_height): return fail("No camera height intersected the production waterline split.")
	for index in CAPTURE_ORDER.size():
		if not select_variant(CAPTURE_ORDER[index]) or not await capture_crossing(index, half_height): return false
	for label in ["entry-air", "half-wet", "submerged", "emerge-first", "emerge-settled"]:
		results[label] = {"wave_clock": frozen[0], "image_difference": compare_capture(label)}
	return state_key() == frozen or fail("The crossing comparison changed wave phase.")

func find_half_wet_height() -> float:
	var crest: float = sea_node.SampleHeight(CROSSING_XZ)
	var best_height := NAN
	var balanced_depth := 0.0
	for step in range(-HALF_WET_SCAN_STEPS, HALF_WET_SCAN_STEPS + 1):
		var height_m := crest + float(step) * HALF_WET_SCAN_STEP_M
		pose_crossing(height_m)
		var split: Vector4 = sea_node.get_instance_shader_parameter(&"split_eye")
		if split.w <= 0.0: continue
		var corners: Vector4 = sea_node.get_instance_shader_parameter(&"split_depths")
		var sign_margin := minf(-corners[corners.min_axis_index()], corners[corners.max_axis_index()])
		if sign_margin > balanced_depth:
			balanced_depth = sign_margin
			best_height = height_m
	return best_height

func capture_crossing(index: int, half_height: float) -> bool:
	var crest: float = sea_node.SampleHeight(CROSSING_XZ)
	submersion.CameraRelocated(eye)
	await settle_crossing(crest + ABOVE_WAVE_M, MATERIAL_WARMUP_FRAMES)
	if waterline.visible or submersion.IsSubmerged or not save_capture("entry-air", index): return fail("Entry did not start above water.")
	await settle_crossing(half_height, CAPTURE_SETTLE_FRAMES)
	if not waterline.visible or not save_capture("half-wet", index): return fail("The waterline split did not draw.")
	await settle_crossing(crest + BELOW_WAVE_M, CAPTURE_SETTLE_FRAMES)
	if not submersion.IsSubmerged or not save_capture("submerged", index): return fail("The camera did not enter water.")
	await settle_crossing(crest + ABOVE_WAVE_M, 1)
	if waterline.visible or submersion.IsSubmerged or not save_capture("emerge-first", index): return fail("The first dry frame did not restore the air view.")
	await settle_crossing(crest + ABOVE_WAVE_M, STEADY_WATERLINE_REST_FRAMES)
	return save_capture("emerge-settled", index)

func settle_crossing(height_m: float, frames: int) -> void:
	for frame in frames:
		pose_crossing(height_m)
		await RenderingServer.frame_post_draw

func pose_crossing(height_m: float) -> void:
	var origin := Vector3(CROSSING_XZ.x, height_m, CROSSING_XZ.y)
	place_camera(origin, origin + CROSSING_FORWARD)
	submersion._process(STEP_SECONDS)

func image_path(label: String, index: int) -> String:
	const VARIANTS := ["a", "b", "a-repeat"]
	return "%s/%s-%s.png" % [comparison_dir, label, VARIANTS[index]]

func save_capture(label: String, index: int) -> bool:
	var path := image_path(label, index)
	return sdr.WritePng(root, path) == OK or fail("Cannot save " + path)

func compare_capture(label: String) -> Dictionary:
	var a := Image.load_from_file(image_path(label, 0))
	var b := Image.load_from_file(image_path(label, 1))
	var repeat := Image.load_from_file(image_path(label, 2))
	var changed := 0
	var background_drift := 0
	var pixels := 0
	for y in range(0, size.y, DIFF_PIXEL_STRIDE):
		for x in range(0, size.x, DIFF_PIXEL_STRIDE):
			var first := a.get_pixel(x, y)
			var last := repeat.get_pixel(x, y)
			pixels += 1
			if channel_delta(first, last) > MAX_CAPTURE_WALL_DRIFT:
				background_drift += 1
			elif channel_delta(first, b.get_pixel(x, y)) >= MIN_VISIBLE_CHANGE:
				changed += 1
	var result := {"repeatable_change_percent": 100.0 * changed / pixels, "a_repeat_drift_percent": 100.0 * background_drift / pixels}
	print("%s repeatable RGB change %.3f%%; A repeat drift %.3f%%" % [label, result.repeatable_change_percent, result.a_repeat_drift_percent])
	return result

func channel_delta(a: Color, b: Color) -> float:
	return maxf(absf(a.r - b.r), maxf(absf(a.g - b.g), absf(a.b - b.b)))

func write_report() -> bool:
	var report := FileAccess.open("%s/%s.json" % [comparison_dir, RunMode.keys()[selected_mode].to_lower()], FileAccess.WRITE)
	if report == null: return fail("Could not open the South Bay comparison report.")
	report.store_string(JSON.stringify({"gpu": RenderingServer.get_video_adapter_name(), "extent": str(size),
		"msaa": root.msaa_3d, "baseline_revision": baseline_revision(), "comparison": Comparison.keys()[comparison], "shots": results}, "\t"))
	return true

func close_patrol() -> void:
	for voice in game.find_children("*", "AudioStreamPlayer3D", true, false): voice.stop()
	for voice in game.find_children("*", "AudioStreamPlayer", true, false): voice.stop()
	game.queue_free()
	await game.tree_exited
	await draw_frames(CAPTURE_SETTLE_FRAMES)
