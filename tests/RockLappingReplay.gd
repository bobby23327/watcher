extends "res://tests/OceanFoamAB.gd"

const BED: Image = preload("res://tests/shared/former_watch/coastal_bed.res")
const SURVEY: Resource = preload("res://tests/shared/former_watch/island_survey_grid.tres")
const CLIFF_Z := 4.0
const EAST_OUTWARD := Vector2.RIGHT
const MASK_OUTPUT := """
	bool outer_cove = water_position.x > 37.5 && water_position.z > 8.5 && water_position.z < 12.0;
	bool above_reef = water_position.x > 38.0 && abs(water_position.z - 4.0) < 5.0 && water_position.y > 0.65;
	bool beyond_cliff = water_position.x > 42.0 && water_position.x < 48.0 && abs(water_position.z - 4.0) < 5.0;
	bool clear_water = outer_cove || above_reef || beyond_cliff;
	float cliff_foam = rock_face_wash(geometric_normal, sightline, FRONT_FACING).foam;
	ALBEDO = vec3(1.0, clear_water ? float(cliff_foam > 0.15) : cliff_foam, clear_water ? 0.25 : 0.50);
	EMISSION = vec3(0.0);
	ALPHA = 1.0;
"""

func run() -> void:
	if not configure() or not set_up_station(): return
	var shore := find_east_cliff()
	if not shore.is_finite(): return
	var lee := "--wind=lee" in OS.get_cmdline_user_args()
	var sea := station.get_node("Weather/Sea")
	sea.SetAirVelocity(4.0 * (EAST_OUTWARD if lee else Vector2.DOWN))
	if "--tide=low" in OS.get_cmdline_user_args(): sea.SetTideLevel(-0.9)
	if "--tide=high" in OS.get_cmdline_user_args(): sea.SetTideLevel(0.9)
	var toe := Vector3(shore.x, 0.4, shore.y)
	eye.look_at_from_position(toe + Vector3(7.2, 2.65, 4.7), toe)
	print("Basalt grazing camera ", eye.position, " target ", toe)
	await draw_frames(warmup_frames)
	if not validate_water(): return
	if "--calm=true" in OS.get_cmdline_user_args(): sea.SetSeaState(Vector2.DOWN)
	var passed := await measure_mask() if run_kind == Run.SOURCES else await record_cliff()
	await release_station()
	quit(0 if passed else 1)

func find_east_cliff() -> Vector2:
	var size_m := Vector2(SURVEY.Size) * SURVEY.CellMeters
	var low: Vector2 = SURVEY.CenterMeters - size_m * 0.5
	for x in range(55, 0, -1):
		var p := Vector2(x, CLIFF_Z)
		var cell := Vector2i((p - low) / SURVEY.CellMeters)
		if BED.get_pixelv(cell).a > 2.0: return p + 0.5 * EAST_OUTWARD
	fail("The camera profile missed the eastern basalt cliff.")
	return Vector2.INF

func record_cliff() -> bool:
	var rid := view.get_viewport_rid()
	var costs := PackedFloat64Array()
	for frame in shot_frames:
		await RenderingServer.frame_post_draw
		if run_kind == Run.TIMING:
			costs.append(RenderingServer.viewport_get_measured_render_time_gpu(rid))
		elif frame % CAPTURE_STRIDE == 0:
			if view.get_texture().get_image().save_png("%s/rock-%04d.png" % [output, frame]) != OK:
				return fail("Failed to save a basalt waterline frame.")
	if run_kind == Run.TIMING:
		if costs.has(0.0): return fail("GPU timing unavailable.")
		var report := FileAccess.open(output + "/gpu.json", FileAccess.WRITE)
		if not report: return fail("Cannot write the cliff timings.")
		report.store_string(JSON.stringify(Array(costs)))
		print("Cliff viewport GPU P50/P95 ", percentile(costs, 0.5), "/", percentile(costs, 0.95))
	return true

func measure_mask() -> bool:
	if not prepare_mask_view(): return false
	var probe := Shader.new()
	var source := water.shader.code
	if not source.contains("RockWash rock_face_wash("): return fail("Missing rock lapping in the production shader.")
	probe.code = source.insert(source.rfind("\n}"), MASK_OUTPUT).replace("render_mode ", "render_mode unshaded, fog_disabled, ")
	if not select_surface(probe): return false
	await draw_frames(MATERIAL_SETTLE_FRAMES)
	var counts: Array[int] = []
	var offshore := Vector2i.ZERO
	for frame in shot_frames:
		await RenderingServer.frame_post_draw
		if frame % CAPTURE_STRIDE != 0: continue
		var pixels := mask_counts(view.get_texture().get_image())
		counts.append(pixels.x)
		offshore += Vector2i(pixels.y, pixels.z)
	eye.look_at_from_position(Vector3(45, 10, 9), Vector3(44, 2, 4))
	await draw_frames(VIEW_SETTLE_FRAMES)
	var distant := mask_counts(view.get_texture().get_image())
	offshore += Vector2i(distant.y, distant.z)
	print("Cliff lip pixels over ", counts.size(), " frames: ", counts.min(), "..", counts.max(), "; open-water hits/samples ", offshore)
	if offshore.y == 0: return fail("The control view missed open water beyond the basalt.")
	if offshore.x > 0: return fail("White rock foam entered the open-water control.")
	if "--calm=true" in OS.get_cmdline_user_args(): return counts.max() == 0 or fail("Calm water retained rock foam.")
	return (counts.min() > 0 and counts.max() > counts.min()) or fail("The cliff lip vanished or stood still.")

func mask_counts(shot: Image) -> Vector3i:
	var result := Vector3i.ZERO
	for y in range(2, shot.get_height() - 2, 2):
		for x in range(2, shot.get_width() - 2, 2):
			var c := shot.get_pixel(x, y)
			if shot.get_format() in [Image.FORMAT_RGBA8, Image.FORMAT_RGB8]: c = c.srgb_to_linear()
			if c.r < 0.98: continue
			if absf(c.b - 0.50) < 0.01 and c.g > 0.15: result.x += 1
			if absf(c.b - 0.25) < 0.005:
				result.z += 1
				result.y += int(c.g > 0.98)
	return result
