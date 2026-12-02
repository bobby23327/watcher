extends SceneTree

enum Run { TIMING, CAPTURE, MASK, REPLAY, SOURCES }
enum Probe { FRESH = 1, SHORE, FILM, CORE }
enum ReplaySea { BREEZE, STORM }

const STATION := preload("res://tests/shared/former_watch/station.tscn")
const SOUTH_BAY_SURVEY := preload("res://tests/shared/former_watch/survey.tres")
const SURFACE := preload("res://world/weather/ocean.gdshader")
const BASELINE_PATH := "res://.godot/foam_ab/baseline.gdshader"
const OUTPUT_PATH := "res://.godot/foam_ab"
const REPLAY_SEAS := {"breeze": ReplaySea.BREEZE, "storm": ReplaySea.STORM}
const AFTERNOON_HOUR := 15.0
const FIXED_FPS := 60
const WARMUP_FRAMES := 480
const SHOT_FRAMES := 144
const VIEW_SETTLE_FRAMES := 16
const CAPTURE_STRIDE := 3
const MASK_STRIDE := 18
const MATERIAL_SETTLE_FRAMES := 2
const SHOTS := [
	["cove", Vector3(-25.0, 4.8, 36.0), Vector3(-18.9, 1.0, 29.6)],
	["piles", Vector3(-2.8, 4.3, 30.3), Vector3(2.0, 0.6, 23.5)],
	["buoy", Vector3(-69.0, 9.8, 13.0), Vector3(-85.0, 1.0, 0.0)],
	["overlook", Vector3(-31.0, 30.0, 24.5), Vector3(-116.0, 4.0, 108.0)],
]

var view: SubViewport
var eye: Camera3D
var station: Node3D
var water: ShaderMaterial
var baseline: Shader
var surface_parameters := {}
var output: String
var run_kind: Run
var replay_sea := ReplaySea.STORM
var variant: String
var size: Vector2i
var warmup_frames: int
var shot_frames: int

func _initialize() -> void:
	call_deferred("run")

func run() -> void:
	if RenderingServer.get_rendering_device() == null or Engine.get_physics_ticks_per_second() != FIXED_FPS:
		fail("The foam comparison requires Forward+ and a 60 Hz physics clock.")
		return
	if not configure(): return
	if not set_up_station(): return
	if not select_surface(baseline if variant == "a" else SURFACE): return
	pose(SHOTS[0], 0)
	await draw_frames(warmup_frames)
	if not validate_water(): return
	var passed: bool
	if run_kind == Run.TIMING:
		passed = await measure()
	elif run_kind == Run.REPLAY:
		passed = await record_replay()
	elif run_kind == Run.SOURCES:
		passed = await record_sources()
	else:
		passed = await capture()
	await release_station()
	quit(0 if passed else 1)

func configure() -> bool:
	var args := {}
	for arg in OS.get_cmdline_user_args():
		if not arg.begins_with("--") or arg.find("=") < 0: return fail("Expected --option=value.")
		args[arg.get_slice("=", 0)] = arg.get_slice("=", 1)
	var mode: String = args.get("--mode", "timing")
	var modes := {"timing": Run.TIMING, "capture": Run.CAPTURE, "mask": Run.MASK, "replay": Run.REPLAY, "sources": Run.SOURCES}
	variant = args.get("--variant", "b")
	if not modes.has(mode) or variant not in ["a", "b"]: return fail("Invalid foam comparison mode or variant.")
	run_kind = modes[mode]
	var sea: String = args.get("--sea", "storm")
	if not REPLAY_SEAS.has(sea): return fail("Choose --sea=breeze or --sea=storm.")
	replay_sea = REPLAY_SEAS[sea]
	var extent: String = args.get("--size", "1920x1080" if run_kind == Run.TIMING else "640x360")
	size = Vector2i(extent.get_slice("x", 0).to_int(), extent.get_slice("x", 1).to_int())
	warmup_frames = str(args.get("--warmup", WARMUP_FRAMES)).to_int()
	shot_frames = str(args.get("--frames", SHOT_FRAMES)).to_int()
	if size.x < 64 or size.y < 64 or warmup_frames < FIXED_FPS or shot_frames < MASK_STRIDE:
		return fail("The viewport and sample intervals are too small.")
	output = args.get("--output", OUTPUT_PATH)
	if DirAccess.make_dir_recursive_absolute(output) != OK: return fail("Cannot create the comparison output directory.")
	if variant == "b" and run_kind in [Run.TIMING, Run.REPLAY, Run.SOURCES]: return true
	var source: String = args.get("--baseline", BASELINE_PATH)
	if not FileAccess.file_exists(source): return fail("Cannot read the baseline ocean shader at " + source)
	baseline = Shader.new()
	baseline.code = FileAccess.get_file_as_string(source)
	return not baseline.code.is_empty() or fail("The baseline shader is empty.")

func set_up_station() -> bool:
	seed(40352)
	view = SubViewport.new()
	view.size = size
	view.own_world_3d = true
	view.msaa_3d = Viewport.MSAA_2X
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(view)
	eye = Camera3D.new()
	eye.fov = 57.0
	eye.far = 2000.0
	view.add_child(eye)
	eye.make_current()
	station = STATION.instantiate()
	station.get_node("Weather/Sea").Survey = SOUTH_BAY_SURVEY
	station.InitialWeather = replay_sea
	view.add_child(station)
	if station.Clock.SetHour(AFTERNOON_HOUR) != OK:
		return fail("Cannot set the observation hour.")
	water = station.get_node("Weather/Sea").material_override as ShaderMaterial
	if water == null: return fail("The station requires a shader material on its sea.")
	if run_kind == Run.TIMING:
		RenderingServer.viewport_set_measure_render_time(view.get_viewport_rid(), true)
	return true

var historical_sea: MeshInstance3D

func select_surface(shader: Shader) -> bool:
	if not is_instance_valid(historical_sea) and not shader.code.contains("ocean_tiles.gdshaderinc"):
		bind_historical_sea()
	if water.shader == shader: return true
	for uniform in water.shader.get_shader_uniform_list():
		var name: StringName = uniform.name
		var value: Variant = water.get_shader_parameter(name)
		surface_parameters[name] = value
	var uniforms := shader.get_shader_uniform_list()
	if uniforms.is_empty(): return fail("Ocean shader failed to expose its parameters.")
	water.shader = shader
	for uniform in uniforms:
		var name: StringName = uniform.name
		if surface_parameters.has(name): water.set_shader_parameter(name, surface_parameters[name])
	return true

func bind_historical_sea() -> void:
	var sea := station.get_node("Weather/Sea") as MultiMeshInstance3D
	var plane := PlaneMesh.new()
	plane.size = Vector2(2, 2)
	var divisions := int(2.0 * water.get_shader_parameter("swell_grid_half_intervals")) - 1
	plane.subdivide_width = divisions
	plane.subdivide_depth = divisions
	historical_sea = MeshInstance3D.new()
	historical_sea.mesh = plane
	historical_sea.material_override = water
	historical_sea.layers = sea.layers
	historical_sea.cast_shadow = sea.cast_shadow
	historical_sea.gi_mode = sea.gi_mode
	historical_sea.custom_aabb = sea.custom_aabb
	sea.add_child(historical_sea)
	sea.multimesh.visible_instance_count = 0
	RenderingServer.frame_pre_draw.connect(copy_historical_sea_parameters.bind(sea))

func copy_historical_sea_parameters(sea: MultiMeshInstance3D) -> void:
	if not is_instance_valid(historical_sea): return
	for parameter in [&"split_eye", &"split_depths", &"launch_searchlight_origin_range", &"launch_bow_fill_origin_range"]:
		var value: Variant = sea.get_instance_shader_parameter(parameter)
		if value != null: historical_sea.set_instance_shader_parameter(parameter, value)

func validate_water() -> bool:
	if view.get_camera_3d() != eye or view.get_texture().get_size() != Vector2(size):
		return fail("The replay requires the configured observation camera and viewport.")
	var clock: float = water.get_shader_parameter("wave_clock")
	var storm: float = water.get_shader_parameter("squall")
	var expected := 1.0 if replay_sea == ReplaySea.STORM else 0.0
	if clock <= 0.0 or absf(storm - expected) >= 0.1:
		return fail("Sea mismatch at %.3f seconds (squall %.3f, expected %.1f)." % [clock, storm, expected])
	for name in ["breakup", "foam_history"]:
		if water.get_shader_parameter(name) is not Texture2D: return fail("Missing sea surface texture " + name)
	return true

func pose(shot: Array, frame: int) -> void:
	var origin: Vector3 = shot[1]
	var target: Vector3 = shot[2]
	var across := (target - origin).cross(Vector3.UP).normalized()
	var t := clampf(float(frame) / shot_frames, 0.0, 1.0)
	var glide := across * (smoothstep(0.0, 1.0, t) - 0.5) * 2.4
	eye.look_at_from_position(origin + glide, target + glide * 0.35)

func measure() -> bool:
	var timings := {}
	for shot in SHOTS:
		pose(shot, 0)
		await draw_frames(VIEW_SETTLE_FRAMES)
		var samples := PackedFloat64Array()
		for frame in shot_frames:
			pose(shot, frame)
			await RenderingServer.frame_post_draw
			var ms := RenderingServer.viewport_get_measured_render_time_gpu(view.get_viewport_rid())
			if ms <= 0.0: return fail("The main viewport returned an empty GPU sample.")
			samples.append(ms)
		timings[shot[0]] = Array(samples)
		print("%s %s %s n=%d P50=%.3f P95=%.3f ms" % [variant, size, shot[0], samples.size(), percentile(samples, 0.50), percentile(samples, 0.95)])
	var path := "%s/timing-%s-%dx%d.json" % [output, variant, size.x, size.y]
	var file := FileAccess.open(path, FileAccess.WRITE)
	if file == null: return fail("Cannot write GPU samples to " + path)
	file.store_string(JSON.stringify(timings))
	return true

func capture() -> bool:
	if run_kind == Run.MASK and not prepare_mask_view(): return false
	var first := baseline if run_kind == Run.CAPTURE else make_probe(baseline)
	var second := SURFACE if run_kind == Run.CAPTURE else make_probe(SURFACE)
	if first == null or second == null: return false
	for shot in SHOTS:
		pose(shot, 0)
		await draw_frames(VIEW_SETTLE_FRAMES)
		for frame in shot_frames:
			pose(shot, frame)
			await RenderingServer.frame_post_draw
			if run_kind == Run.CAPTURE and frame % CAPTURE_STRIDE == 0:
				if not await capture_pair(first, second, "%s/%s-%03d" % [output, shot[0], frame]): return false
			elif run_kind == Run.MASK and frame % MASK_STRIDE == 0:
				var probe := Probe.SHORE if shot[0] in ["cove", "piles"] else Probe.FRESH
				if not await capture_pair(first, second, "%s/%s-mask-%03d" % [output, shot[0], frame], probe): return false
	return true

func record_replay() -> bool:
	for shot in SHOTS:
		pose(shot, 0)
		await draw_frames(VIEW_SETTLE_FRAMES)
		for frame in shot_frames:
			pose(shot, frame)
			await RenderingServer.frame_post_draw
			if frame % CAPTURE_STRIDE != 0: continue
			var path := "%s/%s-%03d.png" % [output, shot[0], frame]
			var image := view.get_texture().get_image()
			if image == null or image.save_png(path) != OK: return fail("Cannot write replay frame " + path)
	return true

func prepare_mask_view() -> bool:
	var environment := view.find_world_3d().environment
	if environment == null: return fail("Coverage masks require the station environment.")
	environment.tonemap_mode = Environment.TONE_MAPPER_LINEAR
	environment.tonemap_exposure = 1.0
	environment.adjustment_enabled = false
	environment.glow_enabled = false
	return true

func record_sources() -> bool:
	if not prepare_mask_view(): return false
	var beauty := water.shader
	var diagnostic := make_probe(beauty)
	if diagnostic == null: return false
	for shot in SHOTS:
		pose(shot, 0)
		await draw_frames(VIEW_SETTLE_FRAMES)
		for frame in shot_frames:
			pose(shot, frame)
			await RenderingServer.frame_post_draw
			if frame % MASK_STRIDE != 0: continue
			paused = true
			for name in Probe:
				if Probe[name] == Probe.CORE and not beauty.code.contains("aerated_core"): continue
				var path := "%s/%s-%03d-%s.png" % [output, shot[0], frame, name.to_lower()]
				if not await read_surface(diagnostic, Probe[name], path): return false
			if not select_surface(beauty): return false
			paused = false
	return true

func capture_pair(first: Shader, second: Shader, path: String, probe: int = 0) -> bool:
	paused = true
	var clock: float = water.get_shader_parameter("wave_clock")
	var history: Texture2D = water.get_shader_parameter("foam_history")
	if not await read_surface(first, probe, path + "-a.png"): return false
	if not await read_surface(second, probe, path + "-b.png"): return false
	var same_state: bool = (clock == water.get_shader_parameter("wave_clock")
		and history == water.get_shader_parameter("foam_history"))
	if not same_state: return fail("Paired captures must share the same wave and foam history step.")
	if not select_surface(SURFACE): return false
	paused = false
	return true

func read_surface(shader: Shader, probe: int, path: String) -> bool:
	if not select_surface(shader): return false
	if probe != 0: water.set_shader_parameter("foam_probe_source", probe)
	await draw_frames(MATERIAL_SETTLE_FRAMES)
	var image := view.get_texture().get_image()
	return (image != null and image.save_png(path) == OK) or fail("Cannot capture " + path)

func make_probe(source: Shader) -> Shader:
	var code := source.code
	const HISTORY := "vec3 history = foam_history_at(p);"
	if code.count(HISTORY) != 1 or not code.contains("void fragment() {"):
		fail("The coverage probe requires the ocean source and history inputs.")
		return null
	code = code.replace("render_mode ", "render_mode unshaded, fog_disabled, ")
	code = isolate_foam_source(code, HISTORY)
	var mode_end := code.find(";", code.find("render_mode "))
	code = code.insert(mode_end + 1, "\nuniform int foam_probe_source;")
	var coverage := "foam"
	if code.contains("float surface_coverage;"):
		coverage = "(foam_probe_source == %d ? sea_foam_light.x : surface_coverage)" % Probe.CORE
	elif code.contains("aerated_core"):
		coverage = "(foam_probe_source == %d ? whitewater.aerated_core : foam)" % Probe.CORE
	var output_code := "\n\tif (!FRONT_FACING) discard;\n\tALBEDO = vec3(1.0, 0.5 * %s, 1.0);\n\tEMISSION = vec3(0.0);\n\tALPHA = 1.0;"
	var shader := Shader.new()
	shader.code = code.insert(code.rfind("\n}"), output_code % coverage)
	return shader

func isolate_foam_source(code: String, history_line: String) -> String:
	var isolate := """
	if (foam_probe_source == %d) history = vec3(0.0);
	else if (foam_probe_source != %d) {
		breaker = 0.0;
		if (foam_probe_source == %d) history.rg = vec2(0.0);
		else history.b = 0.0;
	}
	""" % [Probe.FRESH, Probe.CORE, Probe.SHORE]
	code = code.replace(history_line, history_line + isolate)
	# The swash and windrows have independent sources outside the offshore history channels.
	code = code.replace("windrow_foam(water_position.xz - orbital_sweep)", "0.0")
	const SWASH_CORE := "add_breaker_core(whitewater, edge.core"
	var shore_or_core := "if (foam_probe_source == %d || foam_probe_source == %d) " % [Probe.SHORE, Probe.CORE]
	return code.replace(SWASH_CORE, shore_or_core + SWASH_CORE)

func draw_frames(count: int) -> void:
	for frame in count:
		await RenderingServer.frame_post_draw

func release_station() -> void:
	paused = false
	for voice in station.find_children("*", "AudioStreamPlayer3D", true, false): voice.stop()
	for voice in station.find_children("*", "AudioStreamPlayer", true, false): voice.stop()
	view.queue_free()
	await view.tree_exited
	await create_timer(0.3).timeout

func percentile(samples: PackedFloat64Array, fraction: float) -> float:
	var ordered := samples.duplicate()
	ordered.sort()
	return ordered[ceili(ordered.size() * fraction) - 1]

func fail(message: String) -> bool:
	push_error(message)
	quit(1)
	return false
