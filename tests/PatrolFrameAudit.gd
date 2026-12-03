extends "res://tests/NativeBeachTiming.gd"

enum LoadCase { BREEZE, STORM, FAST, CALM_ENTRY, WALK, PEAK }
const CASES := {"breeze": LoadCase.BREEZE, "storm": LoadCase.STORM,
	"fast": LoadCase.FAST, "calm_entry": LoadCase.CALM_ENTRY, "walk": LoadCase.WALK, "peak": LoadCase.PEAK}
const DEAD_CALM := 2
const FAST_RATE := 20.0
const PRE_ENTRY_FRAMES := 60
const EDGE_PRIORITY := 100000
const WALK_LEG_FRAMES := 90
const MIN_PATROL_TRAVEL_M := 1.0
const COMPLETE_CALM := 1.0
const MS_PER_SECOND := 1000.0
const MAX_RAIN_MM_H := 100.0
const PEAK_WIND_M_S := 40.0
const PEAK_BEARING_DEGREES := 230.0
const SQUALL := 1
const VOYAGE_FIXTURE := "voyage-fixture.json"
const SETTINGS_FIXTURE := "settings-fixture.cfg"
const WALK_LEFT := &"survey_left"
const WALK_RIGHT := &"survey_right"
const COUNTERS := preload("res://tests/PatrolAuditCounters.cs")
const AUDIT_SCHEMA := 2
const TRIAL_OPTION := "--audit-run-id="
const PAINT_PROFILE := "user://oil-paint.cfg"
const FIELDS := ["frame", "wall_ms", "root_gpu_ms", "main_bytes_total", "process_bytes_estimate_total",
	"gen0_total", "gen1_total", "gen2_total", "draw_calls", "primitives", "video_bytes",
	"wave_s", "calm", "particle_gain", "gull_exact_total", "gull_broad_total", "pso_draw_total",
	"engine_physics_monitor_ms", "root_visible_draws", "root_shadow_draws", "pso_mesh_total",
	"pso_surface_total", "pso_specialization_total", "pso_canvas_total", "crest_instances",
	"render_wall_ms", "render_texture_bytes", "render_buffer_bytes", "root_cpu_ms",
	"nodes", "root_visible_primitives", "root_shadow_primitives"]

class Interval extends RefCounted:
	var start_usec := 0
	var elapsed_usec := 0

class Edge extends Node:
	var span: Interval
	var opening: bool

	func stamp() -> void:
		var now := Time.get_ticks_usec()
		if opening:
			span.start_usec = now
		else:
			span.elapsed_usec += now - span.start_usec

	func _process(_dt: float) -> void: stamp()
	func _physics_process(_dt: float) -> void: stamp()

var scenario: LoadCase
var spans: Dictionary[String, Interval] = {}
var counters := COUNTERS.new()
var gulls: Node
var crests: MultiMeshInstance3D
var records: Array[PackedFloat64Array] = []
var header := PackedStringArray(FIELDS)
var viewport_rid: RID
var start_totals: Dictionary
var player: Node3D
var start_position: Vector3
var max_travel_m := 0.0
var peak_samples: Array = []
var render_started_usec := 0
var capture_started_unix_ms := 0
var capture_finished_unix_ms := 0
var capture_eye := Vector3.ZERO
var fixed_frame_clock := false
var trial_id := ""
var replay_evidence: Dictionary

func run() -> void:
	if not configure() or not choose_case(): return
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with(TRIAL_OPTION): trial_id = arg.trim_prefix(TRIAL_OPTION)
	fixed_frame_clock = counters.UsesFixedFrameClock()
	if scenario == LoadCase.FAST and fixed_frame_clock:
		fail("The 20x storm audit requires real elapsed time.")
		return
	if RenderingServer.get_rendering_device() == null or Engine.physics_ticks_per_second != FIXED_FPS:
		fail("Patrol audit needs Forward+ and 60 physics ticks per second.")
		return
	scene = Scene.PATROL
	beach_camera = BeachCamera.PLAYER
	replay_sea = ReplaySea.BREEZE if scenario in [LoadCase.BREEZE, LoadCase.WALK, LoadCase.PEAK] else ReplaySea.STORM
	if not await start_patrol() or not check_native_target(): return
	viewport_rid = root.get_viewport_rid()
	RenderingServer.viewport_set_measure_render_time(viewport_rid, true)
	RenderingServer.frame_pre_draw.connect(mark_render_start)
	install_spans()
	if not await settle_capture(): return
	if not await measure_case(): return
	print("Patrol audit completed ", CASES.find_key(scenario), " frames=", records.size(), " output=", output)
	await release_patrol()
	quit()

func configure_patrol(patrol: Node3D) -> bool:
	if typeof(patrol.get("SuspendOnFocusLoss")) != TYPE_BOOL:
		return fail("The audit requires the patrol's pre-tree focus setting.")
	# Window focus changes stop player physics and the automatic wave program.
	patrol.set("SuspendOnFocusLoss", false)
	patrol.set("VoyageSavePath", ProjectSettings.globalize_path(output.path_join(VOYAGE_FIXTURE)))
	patrol.get_node("SettingsPanel").set("ConfigPath", output.path_join(SETTINGS_FIXTURE))
	return patrol.get("SuspendOnFocusLoss") == false or fail("Cannot keep the audit patrol active.")

func settle_capture() -> bool:
	if not activate_capture_rate(): return false
	await draw_frames(TIMING_RESIZE_SETTLE_FRAMES)
	return true

func activate_capture_rate() -> bool:
	return scenario != LoadCase.FAST or station.Clock.SetRateMultiplier(FAST_RATE) == OK or fail("Cannot activate 20x.")

func release_patrol() -> void:
	if scenario == LoadCase.PEAK: counters.EndPeak()
	for voice in game.find_children("*", "AudioStreamPlayer3D", true, false): voice.stop()
	for voice in game.find_children("*", "AudioStreamPlayer", true, false): voice.stop()
	game.queue_free()
	await game.tree_exited
	await draw_frames(2)

func choose_case() -> bool:
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--case=") and CASES.has(arg.trim_prefix("--case=")):
			scenario = CASES[arg.trim_prefix("--case=")]
			return true
	return fail("Choose a case from " + str(CASES.keys()))

func install_spans() -> void:
	var weather: Node = station.get_node("Weather")
	var sea: Node = weather.get_node("Sea")
	gulls = weather.get_node("Gulls")
	player = game.get_node("Player")
	start_position = player.global_position
	if scenario == LoadCase.PEAK: counters.BeginPeak(station)
	crests = sea.get_node("CrestFronts")
	bound_scene_tick(false)
	bound_scene_tick(true)
	bound_callback(weather, "weather_us", false)
	bound_callback(sea, "ocean_us", false)
	bound_callback(sea, "ocean_physics_us", true)
	bound_callback(gulls, "gulls_us", true)
	bound_callback(game.get_node("Player"), "player_process_us", false)
	bound_callback(game.get_node("Player"), "player_physics_us", true)
	bound_callback(station.get_node("BasaltIsland/Littoral/ShingleAndWrack"), "strandline_us", true)
	bound_callback(station.get_node("SurfaceRain/Splashes"), "rain_splashes_us", true)
	header.append_array(PackedStringArray(spans.keys()))
	header.append("physics_ticks_total")

func make_edge(span: Interval, opening: bool, physics: bool, priority: int, parent: Node, edge: Edge = null) -> Edge:
	if edge == null: edge = Edge.new()
	edge.span = span
	edge.opening = opening
	edge.process_priority = priority
	edge.process_physics_priority = priority
	parent.add_child(edge)
	edge.set_process(not physics)
	edge.set_physics_process(physics)
	return edge

func mark_render_start() -> void:
	render_started_usec = Time.get_ticks_usec()

func bound_scene_tick(physics: bool) -> void:
	var span := Interval.new()
	spans["scene_physics_us" if physics else "scene_process_us"] = span
	make_edge(span, true, physics, -EDGE_PRIORITY, root)
	make_edge(span, false, physics, EDGE_PRIORITY, root)

func bound_callback(node: Node, label: String, physics: bool) -> void:
	# Equal-priority callbacks follow tree order. Bracket the node before its children run.
	var span := Interval.new()
	spans[label] = span
	var priority := node.process_physics_priority if physics else node.process_priority
	var parent := node.get_parent()
	var before := make_edge(span, true, physics, priority, parent)
	parent.move_child(before, node.get_index())
	var after := make_edge(span, false, physics, priority, node)
	node.move_child(after, 0)

func measure_case() -> bool:
	if scenario == LoadCase.CALM_ENTRY and shot_frames <= PRE_ENTRY_FRAMES + ceili(station.Ocean.TransitionSeconds * FIXED_FPS):
		return fail("Calm entry needs samples covering the full sea transition.")
	records.resize(shot_frames)
	record_frame(0, 0, Time.get_ticks_usec())
	await RenderingServer.frame_post_draw
	if not begin_capture(): return false
	var previous := Time.get_ticks_usec()
	for i in shot_frames:
		if not drive_case(i): return false
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_usec()
		if not player.is_physics_processing():
			return fail("Patrol player physics stopped during frame %d." % i)
		record_frame(i, (now - previous) / US_PER_MS, now)
		previous = now
	capture_finished_unix_ms = int(Time.get_unix_time_from_system() * MS_PER_SECOND)
	var end_totals := totals()
	if not validate_capture(): return false
	if not trial_id.is_empty() and not check_native_target(): return false
	return write_capture(end_totals)

func begin_capture() -> bool:
	if not trial_id.is_empty(): replay_evidence = capture_replay_evidence()
	for span: Interval in spans.values(): span.elapsed_usec = 0
	start_totals = totals()
	capture_eye = eye.global_position
	capture_started_unix_ms = int(Time.get_unix_time_from_system() * MS_PER_SECOND)
	return true

func capture_replay_evidence() -> Dictionary:
	var extent := Vector2i(target.get_texture().get_size())
	var internal_extent := Vector2i(Vector2(extent) * target.scaling_3d_scale)
	var paint_profile := FileAccess.get_sha256(PAINT_PROFILE) if FileAccess.file_exists(PAINT_PROFILE) else "project-default"
	return {"fixture": get_script().resource_path, "scene": game.scene_file_path,
		"weather": int(station.Weather), "start_hour": AFTERNOON_HOUR, "capture_hour": float(station.Clock.Hour),
		"seed": PATROL_SEED, "warmup_frames": warmup_frames, "size": str(extent), "internal_size": str(internal_extent),
		"scale": target.scaling_3d_scale, "scale_mode": target.scaling_3d_mode, "screen_space_aa": target.screen_space_aa,
		"taa": target.use_taa, "hdr_2d": target.use_hdr_2d, "mesh_lod_threshold": target.mesh_lod_threshold,
		"occlusion_culling": target.use_occlusion_culling, "paint_profile": paint_profile,
		"camera_fov": eye.fov, "camera_near": eye.near, "camera_far": eye.far,
		"vsync": DisplayServer.window_get_vsync_mode(), "max_fps": Engine.max_fps,
		"physics_ticks_per_second": Engine.physics_ticks_per_second, "cache_policy": "reused-project-profile"}

func capture_host_evidence() -> Dictionary:
	var end_eye := eye.global_position
	return {"schema_version": AUDIT_SCHEMA, "run_id": trial_id, "process_id": OS.get_process_id(),
		"executable": OS.get_executable_path(), "project": ProjectSettings.globalize_path("res://"),
		"capture_end_eye": [end_eye.x, end_eye.y, end_eye.z], "debug_build": OS.is_debug_build(),
		"engine_version": Engine.get_version_info().string, "cpu": OS.get_processor_name(),
		"driver": RenderingServer.get_current_rendering_driver_name(), "renderer": RenderingServer.get_current_rendering_method(),
		"device_vendor": RenderingServer.get_video_adapter_vendor(), "adapter_api": RenderingServer.get_video_adapter_api_version(),
		"adapter_driver": Array(OS.get_video_adapter_driver_info())}

func drive_case(i: int) -> bool:
	if scenario == LoadCase.WALK and i % WALK_LEG_FRAMES == 0:
		var left := (i / WALK_LEG_FRAMES) % 2 == 0
		Input.action_release(WALK_RIGHT if left else WALK_LEFT)
		Input.action_press(WALK_LEFT if left else WALK_RIGHT)
	if i != PRE_ENTRY_FRAMES: return true
	if scenario == LoadCase.CALM_ENTRY and station.SetWeather(DEAD_CALM) != OK: return fail("Cannot start dead calm.")
	if scenario == LoadCase.PEAK:
		if station.SetWeather(SQUALL) != OK: return fail("Cannot start the evacuation.")
		station.Ocean.SetWindOverride(PEAK_BEARING_DEGREES, PEAK_WIND_M_S)
		station.Ocean.SetRainOverride(MAX_RAIN_MM_H)
	return true

func validate_capture() -> bool:
	if scenario == LoadCase.WALK:
		Input.action_release(WALK_LEFT)
		Input.action_release(WALK_RIGHT)
		if max_travel_m <= MIN_PATROL_TRAVEL_M: return fail("The patrol never walked a metre.")
	if target.get_camera_3d() != eye: return fail("The benchmark lost the player camera.")
	var wall_column := header.find("wall_ms")
	var gpu_column := header.find("root_gpu_ms")
	var wave_column := header.find("wave_s")
	for row in records:
		if row[wall_column] <= 0 or row[gpu_column] <= 0 or not is_finite(row[wave_column]):
			return fail("Missing frame timing or nonfinite sea clock.")
	if scenario == LoadCase.CALM_ENTRY and float(water.get_shader_parameter("anomaly")) < COMPLETE_CALM:
		return fail("The sampled window did not reach dead calm.")
	return true

func totals() -> Dictionary:
	var collections: Vector3i = counters.Collections()
	return {"main": counters.MainBytes(), "process": counters.ProcessBytes(true),
		"gen": [collections.x, collections.y, collections.z]}

func record_frame(i: int, wall: float, drawn_usec: int) -> void:
	if scenario == LoadCase.WALK: max_travel_m = maxf(max_travel_m, start_position.distance_to(player.global_position))
	if scenario == LoadCase.PEAK:
		var peak: Vector4 = counters.PeakSample()
		peak_samples.append([peak.x, peak.y, peak.z, peak.w])
	records[i] = sample_frame(i, wall, drawn_usec)

func sample_frame(i: int, wall: float, drawn_usec: int) -> PackedFloat64Array:
	var row := frame_fields(i, wall, drawn_usec)
	for span: Interval in spans.values():
		row.append(span.elapsed_usec)
		span.elapsed_usec = 0
	row.append(Engine.get_physics_frames())
	return row

func frame_fields(i: int, wall: float, drawn_usec: int) -> PackedFloat64Array:
	var collections: Vector3i = counters.Collections()
	var sweep: Vector2i = counters.GullSweeps(gulls)
	return PackedFloat64Array([i, wall, RenderingServer.viewport_get_measured_render_time_gpu(viewport_rid),
		counters.MainBytes(), counters.ProcessBytes(false), collections.x, collections.y, collections.z,
		Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME),
		Performance.get_monitor(Performance.RENDER_TOTAL_PRIMITIVES_IN_FRAME),
		Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED), water.get_shader_parameter("wave_clock"),
		water.get_shader_parameter("anomaly"), water.get_shader_parameter("particle_wave_gain"),
		sweep.x, sweep.y, Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW),
		Performance.get_monitor(Performance.TIME_PHYSICS_PROCESS) * US_PER_MS,
		target.get_render_info(Viewport.RENDER_INFO_TYPE_VISIBLE, Viewport.RENDER_INFO_DRAW_CALLS_IN_FRAME),
		target.get_render_info(Viewport.RENDER_INFO_TYPE_SHADOW, Viewport.RENDER_INFO_DRAW_CALLS_IN_FRAME),
		Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_MESH),
		Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE),
		Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SPECIALIZATION),
		Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_CANVAS), crests.multimesh.visible_instance_count,
		(drawn_usec - render_started_usec) / US_PER_MS,
		Performance.get_monitor(Performance.RENDER_TEXTURE_MEM_USED),
		Performance.get_monitor(Performance.RENDER_BUFFER_MEM_USED),
		RenderingServer.viewport_get_measured_render_time_cpu(viewport_rid),
		Performance.get_monitor(Performance.OBJECT_NODE_COUNT),
		target.get_render_info(Viewport.RENDER_INFO_TYPE_VISIBLE, Viewport.RENDER_INFO_PRIMITIVES_IN_FRAME),
		target.get_render_info(Viewport.RENDER_INFO_TYPE_SHADOW, Viewport.RENDER_INFO_PRIMITIVES_IN_FRAME)])

func write_capture(end_totals: Dictionary) -> bool:
	var file := FileAccess.open(output + "/audit.json", FileAccess.WRITE)
	if file == null: return fail("Cannot open the audit output.")
	var rows := []
	for row in records: rows.append(Array(row))
	var metadata := {"scenario": CASES.find_key(scenario), "size": str(target.size), "msaa": target.msaa_3d,
		"device": RenderingServer.get_video_adapter_name(), "rate": station.Clock.RateMultiplier,
		"switch_frame": PRE_ENTRY_FRAMES if scenario == LoadCase.CALM_ENTRY else -1,
		"start": start_totals, "end": end_totals, "columns": Array(header), "frames": rows}
	metadata.max_travel_m = max_travel_m
	metadata.capture_unix_ms = [capture_started_unix_ms, capture_finished_unix_ms]
	metadata.capture_eye = [capture_eye.x, capture_eye.y, capture_eye.z]
	metadata.fixed_frame_clock = fixed_frame_clock
	if scenario == LoadCase.PEAK:
		metadata.peak_columns = ["weather_wind_m_s", "weather_rain_mm_h", "cpu_rock_strikes_total", "offshore_gulls"]
		metadata.peak_samples = peak_samples.slice(1)
		metadata.switch_frame = PRE_ENTRY_FRAMES
	if not trial_id.is_empty():
		metadata.merge(replay_evidence, true)
		metadata.merge(capture_host_evidence())
	file.store_string(JSON.stringify(metadata))
	return true
