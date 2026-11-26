extends "res://tests/ShorelineCrossing.gd"

const CAMERA_OFFSET_M := Vector3(0.8, 7.4, -6.2)
const PATROL := preload("res://game/player.tscn")
const PATROL_EYE_HEIGHT_M := 1.58
const DRY_STANCE_M := Vector2(0.0, -1.75)
const ALONGSHORE_STANCE_M := Vector2(5.0, -4.0)
enum BeachCamera { OVERLOOK, PLAYER, ALONGSHORE }
const BEACH_CAMERAS := {"overlook": BeachCamera.OVERLOOK, "player": BeachCamera.PLAYER, "alongshore": BeachCamera.ALONGSHORE}
const RECORD_STRIDE := 1
const PIXEL_STRIDE := 4
const MIN_LIP_PIXEL_SHARE := 0.04
const MAX_DEEP_LIP_SHARE := 0.05
const MIN_ALONGSHORE_OBSERVATION_FRAMES := 180
const BROAD_LIP_SHARE := 0.65
const EXPOSED_WATER_LIP_SHARE := 0.50
const MIN_SWASH_PHASE_FRAMES := 30
const CAPTURED_SHORE_TEXTURES := [&"coastal_impacts", &"coastal_footprints", &"wind_sea_detail", &"breakup"]
enum Layer { FULL, SAND, HISTORY_SHORE, HISTORY_OFFSHORE, FRESH, SWASH, WINDROWS, SURFACE_FOAM, CREST_MESH, CAUSTICS, REPEAT }
const HISTORY_SAMPLE := "vec3 history = foam_history_at(p);"
const SWASH_SAMPLE := "add_breaker_core(whitewater, edge.core"
const WINDROW_SAMPLE := "windrow_foam(water_position.xz - orbital_sweep)"
const WET_CUT := "if (edge.opacity <= 0.0) discard;"
const FREEZE_FOAM := "whitewater = Whitewater(0.0, 0.0, 0.0, 0.0, 0.0);"
const VISIBLE_LUMA_STEP := 0.04
const TIMING_WARMUP_SIZE := Vector2i(160, 90)
const TIMING_RESIZE_SETTLE_FRAMES := 48
const EXPOSED_SAND_OUTPUT := """
	ALBEDO = COLOR.r > 0.20 ? vec3(0.02, 0.06, 0.96) : vec3(0.0);
	EMISSION = vec3(0.0);
"""
const PROBE_OUTPUT := """
	if (!FRONT_FACING || surveyed_sand(sounding.y) < 0.5) discard;
	float survey_m = water_position.y - coastal_bed_sample(water_position.xz).a;
	CoastContact recent = coast_impact(water_position.xz, wave_clock);
	bool active = recent.energy > 0.0 && recent.age < SWASH_DURATION_S;
	bool shallow = survey_m >= 0.05 && survey_m <= 0.40;
	float region = shallow ? (active ? 0.25 : 0.55) : (survey_m > 0.75 ? 0.04 : 0.83);
	ALBEDO = vec3(1.0, 0.5 * edge.core * edge.opacity, region);
	EMISSION = vec3(0.0);
	ALPHA = 1.0;
"""

var visits: Array[Dictionary] = []
var isolated_frame := -1
var beach_camera := BeachCamera.OVERLOOK

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("Beach swash replay needs a real Forward+ viewport.")
		return
	if not configure(): return
	if not select_isolation_frame(): return
	if not choose_beach_camera(): return
	if run_kind not in [Run.REPLAY, Run.SOURCES, Run.TIMING]:
		fail("Choose --mode=replay, --mode=sources or --mode=timing.")
		return
	if not await start_at_beach(): return
	var passed: bool
	if run_kind == Run.TIMING: passed = await time_beach()
	elif isolated_frame >= 0: passed = await record_layer_removals()
	else: passed = await record_beach()
	await release_station()
	quit(0 if passed else 1)

func start_at_beach() -> bool:
	var target_size := size
	if run_kind == Run.TIMING: size = TIMING_WARMUP_SIZE
	if not set_up_station(): return false
	pose(SHOTS[0], 0)
	await draw_frames(warmup_frames)
	if not validate_water(): return false
	var shore := beach_intersection()
	if not shore.is_finite(): return false
	place_beach_camera(shore)
	if not prepare_beach_surface(): return false
	size = target_size
	view.size = target_size
	await draw_frames(TIMING_RESIZE_SETTLE_FRAMES if run_kind == Run.TIMING else VIEW_SETTLE_FRAMES)
	return validate_water()

func choose_beach_camera() -> bool:
	const OPTION := "--camera="
	for arg in OS.get_cmdline_user_args():
		if not arg.begins_with(OPTION): continue
		var choice := arg.trim_prefix(OPTION)
		if not BEACH_CAMERAS.has(choice): return fail("Choose --camera=overlook, --camera=player or --camera=alongshore.")
		beach_camera = BEACH_CAMERAS[choice]
	return true

func place_beach_camera(shore: Vector2) -> void:
	var target := Vector3(shore.x, bed_y(shore), shore.y)
	if beach_camera == BeachCamera.OVERLOOK:
		eye.look_at_from_position(target + CAMERA_OFFSET_M, target)
		return
	var patrol := PATROL.instantiate()
	var lens := patrol.get_node("Lens") as Camera3D
	eye.fov = lens.fov
	eye.near = lens.near
	eye.far = lens.far
	patrol.free()
	var stance := shore + (ALONGSHORE_STANCE_M if beach_camera == BeachCamera.ALONGSHORE else DRY_STANCE_M)
	eye.look_at_from_position(Vector3(stance.x, bed_y(stance) + PATROL_EYE_HEIGHT_M, stance.y), target)

func time_beach() -> bool:
	var timings := PackedFloat64Array()
	for frame in shot_frames:
		await RenderingServer.frame_post_draw
		var ms := RenderingServer.viewport_get_measured_render_time_gpu(view.get_viewport_rid())
		if ms <= 0.0: return fail("No GPU timestamp for the coastal observation viewport.")
		timings.append(ms)
	var path := "%s/beach-timing-%s-%dx%d.json" % [output, variant, size.x, size.y]
	var report := FileAccess.open(path, FileAccess.WRITE)
	if report == null: return fail("Cannot write " + path)
	report.store_string(JSON.stringify({"beach": Array(timings)}))
	report.close()
	print("%s beach %s n=%d P50=%.3f P95=%.3f ms" % [variant, size, timings.size(),
		percentile(timings, 0.5), percentile(timings, 0.95)])
	return true

func prepare_beach_surface() -> bool:
	var production := baseline if variant == "a" else SURFACE
	if variant == "a" and not use_recorded_sand(): return false
	if run_kind in [Run.REPLAY, Run.TIMING] or isolated_frame >= 0: return select_surface(production)
	if not prepare_mask_view(): return false
	if not mark_exposed_sand(): return false
	var code := production.code
	var insertion := code.rfind("\n}")
	if insertion < 0 or not code.contains("SwashEdge edge") or not code.contains("void fragment() {"):
		return fail("The beach probe requires the production fragment's swash coverage.")
	var probe := Shader.new()
	code = code.insert(insertion, PROBE_OUTPUT)
	probe.code = code.replace("render_mode ", "render_mode unshaded, fog_disabled, ")
	return select_surface(probe)

func select_isolation_frame() -> bool:
	const OPTION := "--probe-frame="
	for arg in OS.get_cmdline_user_args():
		if not arg.begins_with(OPTION): continue
		var value := arg.trim_prefix(OPTION)
		if not value.is_valid_int(): return fail("Expected a nonnegative --probe-frame.")
		isolated_frame = value.to_int()
		if isolated_frame < 0: return fail("Expected a nonnegative --probe-frame.")
	return true

func switched_ocean(beauty: Shader, layer: Layer) -> Shader:
	var edits := {
		Layer.HISTORY_SHORE: [HISTORY_SAMPLE, HISTORY_SAMPLE + " history.b = 0.0;"],
		Layer.HISTORY_OFFSHORE: [HISTORY_SAMPLE, HISTORY_SAMPLE + " history.rg = vec2(0.0);"],
		Layer.FRESH: [HISTORY_SAMPLE, HISTORY_SAMPLE + " breaker = 0.0;"],
		Layer.SWASH: [SWASH_SAMPLE, "add_breaker_core(whitewater, 0.0 * edge.core"],
		Layer.WINDROWS: [WINDROW_SAMPLE, "0.0"],
		Layer.SURFACE_FOAM: [WET_CUT, WET_CUT + FREEZE_FOAM],
	}
	if not edits.has(layer): return beauty
	var edit: Array = edits[layer]
	if beauty.code.count(edit[0]) != 1:
		fail("Layer removal could not identify " + str(Layer.keys()[layer]) + " in the production shader.")
		return null
	var shader := Shader.new()
	shader.code = beauty.code.replace(edit[0], edit[1])
	return shader

func layer_stats(reference: Image, image: Image) -> Dictionary:
	var changed := 0
	var pixels := 0
	var biggest := 0.0
	var abs_sum := 0.0
	for y in range(0, image.get_height(), 2):
		for x in range(0, image.get_width(), 2):
			var a := reference.get_pixel(x, y).srgb_to_linear().get_luminance()
			var b := image.get_pixel(x, y).srgb_to_linear().get_luminance()
			var delta := absf(a - b)
			abs_sum += delta
			biggest = maxf(biggest, delta)
			changed += int(delta > VISIBLE_LUMA_STEP)
			pixels += 1
	return {"affected_fraction": float(changed) / pixels, "max_delta": biggest, "mean_delta": abs_sum / pixels}

func grab_layers(beauty: Shader, reference: Image) -> bool:
	var shelf := sand_material()
	var swash: float = shelf.get_shader_parameter("swash_activity")
	var caustic: float = shelf.get_shader_parameter("caustic_strength")
	var crest := station.get_node("Weather/Sea/CrestFronts") as MultiMeshInstance3D
	var visible := crest.visible
	var stats := {}
	for id in Layer.values():
		var layer: Layer = id
		var modified := switched_ocean(beauty, layer)
		if modified == null or not select_surface(modified): return false
		crest.visible = visible and layer != Layer.CREST_MESH
		shelf.set_shader_parameter("swash_activity", 0.0 if layer == Layer.SAND else swash)
		shelf.set_shader_parameter("caustic_strength", 0.0 if layer == Layer.CAUSTICS else caustic)
		await draw_frames(MATERIAL_SETTLE_FRAMES)
		var image := view.get_texture().get_image()
		var label := str(Layer.keys()[layer]).to_lower()
		if image.save_png("%s/frame-%04d-%s.png" % [output, isolated_frame, label]) != OK: return fail("Cannot capture " + label)
		stats[label] = layer_stats(reference, image)
	var report := FileAccess.open(output + "/layers.json", FileAccess.WRITE)
	if report == null: return fail("Cannot write the isolated layer report.")
	report.store_string(JSON.stringify(stats, "  "))
	report.close()
	print("Frozen frame ", isolated_frame, " surface contribution readback: ", stats)
	return true

func record_layer_removals() -> bool:
	await draw_frames(isolated_frame + 1)
	paused = true
	var clock: float = water.get_shader_parameter("wave_clock")
	var time_scale := Engine.time_scale
	Engine.time_scale = 0.0
	await draw_frames(MATERIAL_SETTLE_FRAMES)
	var reference := view.get_texture().get_image()
	var ok := await grab_layers(water.shader, reference)
	Engine.time_scale = time_scale
	paused = false
	return ok and (clock == water.get_shader_parameter("wave_clock") or fail("Isolated renders advanced the sea clock."))

func use_recorded_sand() -> bool:
	const OPTION := "--sand-baseline="
	for arg in OS.get_cmdline_user_args():
		if not arg.begins_with(OPTION): continue
		var path := arg.trim_prefix(OPTION)
		if not FileAccess.file_exists(path): return fail("Cannot read the recorded sediment shader at " + path)
		var recorded := Shader.new()
		recorded.code = FileAccess.get_file_as_string(path)
		return select_sand_shader(recorded) and bind_recorded_shore(recorded)
	return true

func bind_recorded_shore(shader: Shader) -> bool:
	var shelf := sand_material()
	for uniform in shader.get_shader_uniform_list():
		if uniform.name in CAPTURED_SHORE_TEXTURES:
			var field: Variant = water.get_shader_parameter(uniform.name)
			if field is not Texture2D: return fail("Missing production field for recorded sand: " + str(uniform.name))
			shelf.set_shader_parameter(uniform.name, field)
		elif uniform.name == &"shore_wave_heading":
			shelf.set_shader_parameter(uniform.name, water.get_shader_parameter(uniform.name))
		elif uniform.name == &"swash_activity":
			shelf.set_shader_parameter(uniform.name, 1.0 - float(water.get_shader_parameter("anomaly")))
	return true

func sand_material() -> ShaderMaterial:
	return station.get_node("BasaltIsland/Littoral/ContinentalShelf").material_override as ShaderMaterial

func select_sand_shader(shader: Shader) -> bool:
	var shelf := sand_material()
	var uniforms := shader.get_shader_uniform_list()
	if uniforms.is_empty(): return fail("Sediment shader failed to expose its parameters.")
	var previous := {}
	for uniform in shelf.shader.get_shader_uniform_list():
		previous[uniform.name] = shelf.get_shader_parameter(uniform.name)
	shelf.shader = shader
	for uniform in uniforms:
		if previous.has(uniform.name): shelf.set_shader_parameter(uniform.name, previous[uniform.name])
	return true

func mark_exposed_sand() -> bool:
	var source := sand_material().shader.code
	var insertion := source.rfind("\n}")
	if insertion < 0 or not source.contains("void fragment() {"): return fail("Missing coastal sediment fragment.")
	var classified := Shader.new()
	classified.code = source.insert(insertion, EXPOSED_SAND_OUTPUT).replace("render_mode ", "render_mode unshaded, fog_disabled, ")
	return select_sand_shader(classified)

func record_beach() -> bool:
	for frame in shot_frames:
		await RenderingServer.frame_post_draw
		if frame % RECORD_STRIDE != 0: continue
		var image := view.get_texture().get_image()
		var path := "%s/beach-%04d.png" % [output, frame]
		if image == null or image.save_png(path) != OK: return fail("Cannot capture " + path)
		if run_kind == Run.SOURCES:
			visits.append(measure_beach(image, frame))
	if run_kind == Run.REPLAY: return true
	var report := FileAccess.open(output + "/beach.json", FileAccess.WRITE)
	if report == null: return fail("Cannot create the swash report.")
	report.store_string(JSON.stringify(visits, "  "))
	report.close()
	return check_shallow_coverage()

func measure_beach(image: Image, frame: int) -> Dictionary:
	var silent := Vector2i.ZERO
	var deep := Vector2i.ZERO
	var silent_core_rows := 0
	var silent_water_rows := 0
	for y in range(PIXEL_STRIDE / 2, image.get_height(), PIXEL_STRIDE):
		for x in range(PIXEL_STRIDE / 2, image.get_width(), PIXEL_STRIDE):
			var pixel := image.get_pixel(x, y).srgb_to_linear()
			if pixel.r < 0.95 or pixel.g > 0.53: continue
			var core := int(pixel.g > 0.10)
			if absf(pixel.b - 0.55) < 0.04:
				silent += Vector2i(1, core)
				silent_core_rows += y * core
				silent_water_rows += y
			elif absf(pixel.b - 0.04) < 0.02:
				deep += Vector2i(1, core)
	return {"frame": frame, "clock_s": water.get_shader_parameter("wave_clock"),
		"quiet_shallows": silent.x, "quiet_lip": silent.y, "deep": deep.x, "deep_lip": deep.y,
		"shallow_row_sum": silent_water_rows, "lip_row_sum": silent_core_rows}

func check_shallow_coverage() -> bool:
	var quiet_frames := 0
	var visible_frames := 0
	var shallows := Vector2i.ZERO
	var deep := Vector2i.ZERO
	for visit in visits:
		deep += Vector2i(visit.deep, visit.deep_lip)
		if visit.quiet_shallows < 16: continue
		quiet_frames += 1
		shallows += Vector2i(visit.quiet_shallows, visit.quiet_lip)
		if float(visit.quiet_lip) / visit.quiet_shallows >= MIN_LIP_PIXEL_SHARE: visible_frames += 1
	print("Quiet shallows with a moving swash lip on %d/%d resolved frames. Deep hits %d/%d." % [
		visible_frames, quiet_frames, deep.y, deep.x])
	if variant == "a": return true
	if quiet_frames < 3 or 2 * visible_frames < quiet_frames: return fail("Shallows lost their lip between discrete impacts.")
	if deep.x < 16 or float(deep.y) / deep.x > MAX_DEEP_LIP_SHARE: return fail("The sand swash reached deep water or the deep control was invisible.")
	if replay_sea == ReplaySea.BREEZE and beach_camera == BeachCamera.ALONGSHORE and quiet_frames >= MIN_ALONGSHORE_OBSERVATION_FRAMES:
		var share := float(shallows.y) / shallows.x
		print("Alongshore breeze lip covers %.1f%% of quiet shallow samples." % (100.0 * share))
		return check_swash_phases()
	return true

func check_swash_phases() -> bool:
	var wide := 0
	var clear := 0
	var longest := Vector2i.ZERO
	for visit in visits:
		if visit.quiet_shallows < 16:
			wide = 0
			clear = 0
			continue
		var cover: float = float(visit.quiet_lip) / visit.quiet_shallows
		wide = wide + 1 if cover >= BROAD_LIP_SHARE else 0
		clear = clear + 1 if cover <= EXPOSED_WATER_LIP_SHARE else 0
		longest = longest.max(Vector2i(wide, clear))
	print("Longest broad foam / exposed-water intervals: %d / %d frames." % [longest.x, longest.y])
	if longest.x < MIN_SWASH_PHASE_FRAMES: return fail("No sustained runup spread a broad swash lip.")
	if longest.y < MIN_SWASH_PHASE_FRAMES: return fail("The shallow beach stayed covered by a continuous foam band.")
	return true
