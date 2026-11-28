extends "res://tests/OceanFoamAB.gd"

const BED: Image = preload("res://tests/shared/former_watch/coastal_bed.res")
const BEACH_X := -10.0
const PROFILE_GRADE := 0.10
const PROFILE_DEPTH_M := 0.04
const FIXTURE_SIZE := Vector2i(321, 181)
const DRAINING_SAND_MEMORY := 0.62
const MAX_RETAINED_SAND_COVER := 0.08
const PROFILE_VERTEX := """
void vertex() {
	water_position = VERTEX;
	world_surface = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	offshore_slope_amplitudes = vec2(0.0); crossed_ridge_air = 0.0;
	surface_gradient = vec2(0); swell_gradient = vec2(0); orbital_sweep = vec2(0);
	foam_drift = vec2(0); inverse_surface_map = vec4(1, 0, 0, 1); crest_height = 0.0; local_crest_m = 0.0;
	crest_compression = 0.0; ripple_exposure = vec2(0);
}
"""
const PROFILE_CONTACT := "if (FRONT_FACING) add_launch_contact(shore, launch, column_m, view_range);"
const FORCE_OVERLAP := "\n\t\tif (test_far_cover) { shore.edge.opacity = 0.0; far_weight = 0.5; }"
const PROFILE_COVER := "apply_pool_cover(connected, ALBEDO, EMISSION, SPECULAR, ALPHA);"
const PROFILE_OUTPUT := """
	if (test_far_cover) {
		ALBEDO = vec3(0.0, ALPHA, 0.0);
		EMISSION = vec3(0.0);
		ALPHA = 1.0;
	} else {
		ALBEDO = vec3(step(3.5, shore.path_m), float(shore.edge.opacity > 0.12 && shore.edge.opacity < 0.88), float(!FRONT_FACING));
		EMISSION = vec3(0.0);
		ALPHA = float(shore.edge.opacity > 0.0);
	}
"""

var profile_surface: ShaderMaterial

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("Shoreline crossing requires a real Forward+ viewport.")
		return
	if OS.get_cmdline_user_args().is_empty():
		if await check_profile(): quit()
		return
	if not configure(): return
	if run_kind != Run.CAPTURE:
		fail("Shoreline crossing requires --mode=capture and the frozen baseline shader.")
		return
	if not set_up_station(): return
	pose(SHOTS[0], 0)
	await draw_frames(warmup_frames)
	if not validate_water(): return
	paused = true
	var shore := beach_intersection()
	if not shore.is_finite(): return
	if not await capture_crossing(shore): return
	if not await capture_sand_lace(shore): return
	await release_station()
	if not await check_profile(): return
	quit()

func bed_y(p: Vector2) -> float:
	var grid := p + Vector2(BED.get_size() - Vector2i.ONE) * 0.5
	var cell := Vector2i(grid.floor())
	var w := grid - Vector2(cell)
	return lerpf(lerpf(BED.get_pixelv(cell).a, BED.get_pixelv(cell + Vector2i.RIGHT).a, w.x),
		lerpf(BED.get_pixelv(cell + Vector2i.DOWN).a, BED.get_pixelv(cell + Vector2i.ONE).a, w.x), w.y)

func column(p: Vector2) -> float:
	return float(station.SeaHeightAt(p)) - bed_y(p)

func beach_intersection() -> Vector2:
	var previous := Vector2(BEACH_X, 21.0)
	var dry := column(previous)
	for step in range(1, 133):
		var point := Vector2(BEACH_X, 21.0 + 0.25 * step)
		var wet := column(point)
		if dry <= 0.0 and wet > 0.0: return previous.lerp(point, -dry / (wet - dry))
		previous = point
		dry = wet
	fail("The frozen wave never crossed the surveyed shell beach.")
	return Vector2.INF

func capture_crossing(shore: Vector2) -> bool:
	var target := Vector3(shore.x, bed_y(shore), shore.y)
	var shelf := station.get_node("BasaltIsland/Littoral/ContinentalShelf").material_override as ShaderMaterial
	var activity: float = shelf.get_shader_parameter("swash_activity")
	for shot in [[-2.2, 0.48], [-0.45, 0.15], [1.1, 0.24], [2.5, -0.12]]:
		var p := shore + Vector2(0.48 * shot[0], shot[0])
		var wave: float = station.SeaHeightAt(p)
		var y := maxf(bed_y(p) + 0.035, wave + shot[1])
		if shot[1] < 0 and y >= wave: return fail("The last camera failed to cross beneath the water surface.")
		eye.look_at_from_position(Vector3(p.x, y, p.y), target + Vector3(0.3, 0.04, 0.0))
		var prefix := "%s/beach-%+.2f" % [output, shot[0]]
		shelf.set_shader_parameter("swash_activity", 0.0)
		if not await read_surface(baseline, 0, prefix + "-before.png"): return false
		shelf.set_shader_parameter("swash_activity", activity)
		if not await read_surface(SURFACE, 0, prefix + "-after.png"): return false
	print("Frozen production beach crossing at ", target)
	return true

func capture_sand_lace(shore: Vector2) -> bool:
	var p := shore
	for step in 20:
		p.y -= 0.16
		if column(p) < -0.16: break
	if column(p) >= -0.16: return fail("Could not find visibly exposed swash sand.")
	var target := Vector3(p.x, bed_y(p), p.y)
	eye.look_at_from_position(target + Vector3(0.4, 2.0, -1.3), target)
	var shelf := station.get_node("BasaltIsland/Littoral/ContinentalShelf").material_override as ShaderMaterial
	# A previously wetted footprint tests the exposed receiver even during a lull.
	bind_sand_memory(shelf)
	shelf.set_shader_parameter("swash_activity", 0.0)
	await draw_frames(MATERIAL_SETTLE_FRAMES)
	var before := view.get_texture().get_image()
	shelf.set_shader_parameter("swash_activity", 1.0)
	await draw_frames(MATERIAL_SETTLE_FRAMES)
	var after := view.get_texture().get_image()
	if before.save_png(output + "/dry-sand-before.png") != OK or after.save_png(output + "/dry-sand-after.png") != OK:
		return fail("Cannot save paired exposed sand images.")
	return check_retained_lace(before, after)

func check_retained_lace(before: Image, after: Image) -> bool:
	var changed := 0
	var samples := 0
	for y in range(after.get_height() / 4, 3 * after.get_height() / 4, 2):
		for x in range(after.get_width() / 4, 3 * after.get_width() / 4, 2):
			samples += 1
			if after.get_pixel(x, y).get_luminance() - before.get_pixel(x, y).get_luminance() > 0.018: changed += 1
	print("Recorded afterwash brightened %d/%d centre-region samples on exposed production sand." % [changed, samples])
	if changed < 12: return fail("No visible retained web remained on the exposed beach.")
	return float(changed) / samples <= MAX_RETAINED_SAND_COVER or fail("A dense sheet hid the openings between the stranded threads.")

func bind_sand_memory(shelf: ShaderMaterial) -> void:
	var last_wash := Image.create_empty(4, 4, false, Image.FORMAT_RGBAF)
	last_wash.fill(Color(0, 0, 0, DRAINING_SAND_MEMORY))
	var memory := ImageTexture.create_from_image(last_wash)
	shelf.set_shader_parameter("foam_previous", memory)
	shelf.set_shader_parameter("foam_history", memory)

func profile_material() -> ShaderMaterial:
	var shader := Shader.new()
	var code := SURFACE.code.replace("render_mode ", "render_mode unshaded, fog_disabled, ")
	var start := code.find("void vertex() {")
	var finish := code.find("\n}", start) + 2
	code = code.substr(0, start) + PROFILE_VERTEX + code.substr(finish)
	assert(code.contains(PROFILE_COVER) and code.contains(PROFILE_CONTACT))
	code = code.replace("shader_type spatial;", "shader_type spatial;\nuniform bool test_far_cover = false;")
	code = code.replace(PROFILE_CONTACT, PROFILE_CONTACT + FORCE_OVERLAP)
	shader.code = code.replace(PROFILE_COVER, PROFILE_COVER + PROFILE_OUTPUT)
	var material := ShaderMaterial.new()
	material.shader = shader
	material.set_shader_parameter("anomaly", 1.0)
	var bed := Image.create_empty(32, 32, false, Image.FORMAT_RGBAF)
	for x in bed.get_width():
		var depth := PROFILE_DEPTH_M + PROFILE_GRADE * (float(x) - 15.5)
		bed.fill_rect(Rect2i(x, 0, 1, 32), Color((depth + 2.0) / 50.0, 0.0, 0.0, -depth))
	material.set_shader_parameter("coastal_bed", ImageTexture.create_from_image(bed))
	return material

func profile_plane(extent: Vector2, material: Material) -> MeshInstance3D:
	var plane := PlaneMesh.new()
	plane.size = extent
	var mesh := MeshInstance3D.new()
	mesh.mesh = plane
	mesh.material_override = material
	view.add_child(mesh)
	return mesh

func setup_profile() -> MeshInstance3D:
	view = SubViewport.new()
	view.size = FIXTURE_SIZE
	view.own_world_3d = true
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(view)
	eye = Camera3D.new()
	eye.environment = Environment.new()
	eye.environment.background_mode = Environment.BG_COLOR
	eye.environment.background_color = Color.BLACK
	view.add_child(eye)
	eye.make_current()
	profile_surface = profile_material()
	profile_plane(Vector2(70, 70), profile_surface)
	var bed := profile_plane(Vector2(40.2, 70), StandardMaterial3D.new())
	bed.rotation.z = -atan(PROFILE_GRADE)
	bed.position = Vector3(19.72, -PROFILE_DEPTH_M - PROFILE_GRADE * 19.72, 0.0)
	var ink := StandardMaterial3D.new()
	ink.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	ink.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	ink.albedo_color = Color.MAGENTA
	ink.render_priority = 80
	var marker := profile_plane(Vector2(60, 60), ink)
	marker.position.y = -0.005
	marker.hide()
	return marker

func profile_pixel(x: float, elevation: float) -> Color:
	var target := Vector3(x, 0, 0)
	eye.look_at_from_position(target + Vector3(0, elevation, 8), target)
	await draw_frames(3)
	return view.get_texture().get_image().get_pixelv(FIXTURE_SIZE / 2)

func check_profile() -> bool:
	var marker := setup_profile()
	var steep := await profile_pixel(0.0, 2.4)
	var grazing := await profile_pixel(0.0, 0.06)
	var underside := await profile_pixel(0.0, -0.02)
	marker.show()
	var dry := await profile_pixel(-0.8, 0.06)
	var wet := await profile_pixel(0.0, 0.06)
	print("4 cm profile steep=", steep, " grazing=", grazing, " underside=", underside, " dry/wet marker=", dry, "/", wet)
	if steep.r > 0.2 or grazing.r < 0.8 or minf(steep.g, grazing.g) < 0.8: return fail("The 4 cm feather changed with oblique ray length.")
	if underside.b < 0.8 or underside.g < 0.8: return fail("The underside lost the moving shallow-water feather.")
	if dry.r < 0.8 or dry.b < 0.8 or dry.g > 0.2 or wet.b > 0.2: return fail("Invisible water wrote depth or the wet control failed to occlude.")
	marker.hide()
	profile_surface.set_shader_parameter("test_far_cover", true)
	var overlap := await profile_pixel(0.0, 2.4)
	if overlap.r > 0.15 or overlap.b > 0.15 or overlap.g < 0.25 or overlap.g > 0.95:
		return fail("Zero shore coverage discarded the partially visible offshore surface: " + str(overlap))
	print("Half-covered offshore surface over a transparent shore: ", overlap)
	view.queue_free()
	await view.tree_exited
	return true
