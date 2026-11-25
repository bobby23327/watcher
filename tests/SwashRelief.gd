extends SceneTree

const PROBE := preload("res://tests/swash_relief.gdshader")
const GRAIN := preload("res://world/weather/wind_sea_detail.res")
const MARINE := preload("res://world/weather/marine_noise.tres")
const FIXTURE_SIZE := Vector2i(120, 80)
const SHORE_SUN := Vector3(0.82, 0.23, 0.53)
const BASELINE_RELIEF_EPSILON := 0.004
const MIN_SWITCHED_SHADOW_SHARE := 0.01
const SAND_FOOTPRINTS_M := [0.008, 0.018, 0.037]
const SUBPIXEL_PAN_STEPS := 8
const COLOR_SETTLE_FRAMES := 2

var view := SubViewport.new()
var key := DirectionalLight3D.new()
var surface := ShaderMaterial.new()

func _initialize() -> void:
	call_deferred("run")

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		stop("Swash relief requires a Forward+ GPU.")
		return
	configure_view()
	if MARINE.get_image() == null: await MARINE.changed
	create_material()
	add_fixture()
	if not await check_light(): return
	if not await check_rotated_coast(): return
	if not await check_residual_threads(): return
	if not await check_sand_drying_edge(): return
	view.queue_free()
	await view.tree_exited
	quit(0)

func configure_view() -> void:
	view.size = FIXTURE_SIZE
	view.own_world_3d = true
	view.use_hdr_2d = true
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(view)
	var eye := Camera3D.new()
	eye.projection = Camera3D.PROJECTION_ORTHOGONAL
	eye.size = 2.0
	view.add_child(eye)
	eye.look_at_from_position(Vector3.UP * 2.0, Vector3.ZERO, Vector3.BACK)
	eye.make_current()
	var environment := Environment.new()
	environment.background_mode = Environment.BG_COLOR
	environment.tonemap_mode = Environment.TONE_MAPPER_LINEAR
	environment.reflected_light_source = Environment.REFLECTION_SOURCE_DISABLED
	view.find_world_3d().environment = environment

func check_sand_drying_edge() -> bool:
	const GRID := Vector2i(6, 4)
	const CELL_M := 0.25
	const PROFILE_STEP_M := 0.01
	var state := Image.create_empty(GRID.x, GRID.y, false, Image.FORMAT_RGH)
	state.fill(Color.BLACK)
	state.fill_rect(Rect2i(3, 0, 3, GRID.y), Color.GREEN)
	surface.set_shader_parameter("u_PoolStateMap", ImageTexture.create_from_image(state))
	surface.set_shader_parameter("u_CoastBounds", Vector4(0, 0, GRID.x * CELL_M, GRID.y * CELL_M))
	surface.set_shader_parameter("measure_wet_sand", true)
	var shot := await picture(false)
	var row := FIXTURE_SIZE.y / 2
	var transition_pixels := 0
	for x in range(2, FIXTURE_SIZE.x - 2):
		if shot.get_pixel(x, row).r > 0.5: transition_pixels += 1
	var width_m := transition_pixels * PROFILE_STEP_M
	print("Wet-sand 10–90%% transition across a 25 cm tidal grid: %.2f m" % width_m)
	if shot.get_pixel(10, row).g > 0.01 or shot.get_pixel(110, row).g < 0.98:
		return stop("The drying front changed the fully dry or saturated controls.")
	if shot.get_pixel(74, row).b > 0.1 or shot.get_pixel(75, row).b < 0.9:
		return stop("Wet-sand filtering changed discrete tide-pool state.")
	return (width_m > 0.22 and width_m < 0.34) or stop("Drying sand has a grid edge or an excessively diffuse fringe.")

func create_material() -> void:
	surface.shader = PROBE
	surface.set_shader_parameter("breakup", MARINE)
	surface.set_shader_parameter("wind_sea_detail", GRAIN)

func add_fixture() -> void:
	var water := MeshInstance3D.new()
	var mesh := PlaneMesh.new()
	mesh.size = Vector2(3.1, 2.1)
	water.mesh = mesh
	water.material_override = surface
	view.add_child(water)
	view.add_child(key)

func sun(direction: Vector3, energy: float) -> void:
	var heading := direction.normalized()
	key.look_at_from_position(heading * 5.0, Vector3.ZERO)
	key.light_energy = energy
	surface.set_shader_parameter("sea_scatter_to_sun", heading)

func picture(relief: bool) -> Image:
	surface.set_shader_parameter("relief_enabled", relief)
	for frame in COLOR_SETTLE_FRAMES: await RenderingServer.frame_post_draw
	return view.get_texture().get_image()

func direct_shadow(heading: Vector3) -> PackedFloat32Array:
	sun(heading, 1.5)
	var clear := await picture(false)
	var shaded := await picture(true)
	var loss := PackedFloat32Array()
	for y in range(2, FIXTURE_SIZE.y - 2):
		for x in range(2, FIXTURE_SIZE.x - 2):
			loss.append(clear.get_pixel(x, y).r - shaded.get_pixel(x, y).r)
	return loss

func check_light() -> bool:
	var east := await direct_shadow(SHORE_SUN)
	var west := await direct_shadow(Vector3(-SHORE_SUN.x, SHORE_SUN.y, -SHORE_SUN.z))
	var brighter_east := 0
	var brighter_west := 0
	for i in east.size():
		if east[i] < -BASELINE_RELIEF_EPSILON or west[i] < -BASELINE_RELIEF_EPSILON:
			return stop("Relief added direct energy on a flat patch.")
		if west[i] - east[i] > BASELINE_RELIEF_EPSILON: brighter_east += 1
		if east[i] - west[i] > BASELINE_RELIEF_EPSILON: brighter_west += 1
	sun(SHORE_SUN, 0.0)
	var sky_clear := await picture(false)
	var sky_shaded := await picture(true)
	print("Swash direct relief reversed ", brighter_east, "/", brighter_west, " of ", east.size(), " pixels")
	if sky_clear.get_data() != sky_shaded.get_data(): return stop("Solar relief changed the sky-only image.")
	if min(brighter_east, brighter_west) < east.size() * MIN_SWITCHED_SHADOW_SHARE:
		return stop("The two opposite solar directions did not exchange illuminated sides.")
	return true

func check_rotated_coast() -> bool:
	const SLOPE := Vector3(0.8, 0.0, 0.6)
	var pose := Transform3D(Basis(Vector3.UP, PI / 2.0), Vector3(320, 7, -120))
	surface.set_shader_parameter("measure_coast_frame", true)
	sun(SHORE_SUN, 0.0)
	var baseline := await picture(true)
	surface.set_shader_parameter("coast_from_world", pose.affine_inverse())
	surface.set_shader_parameter("slope_world", pose.basis * SLOPE)
	sun(pose.basis * SHORE_SUN, 0.0)
	var turned := await picture(true)
	surface.set_shader_parameter("coast_from_world", Transform3D.IDENTITY)
	surface.set_shader_parameter("slope_world", SLOPE)
	surface.set_shader_parameter("measure_coast_frame", false)
	var peak := Vector2.ZERO
	var error := Vector2.ZERO
	for y in range(2, FIXTURE_SIZE.y - 2):
		for x in range(2, FIXTURE_SIZE.x - 2):
			var a := baseline.get_pixel(x, y)
			var b := turned.get_pixel(x, y)
			peak = peak.max(Vector2(a.r, a.g))
			error = error.max(Vector2(absf(a.r - b.r), absf(a.g - b.g)))
	if minf(peak.x, peak.y) <= BASELINE_RELIEF_EPSILON:
		return stop("Rotated shore fixture needs foam shadow and retained sand threads.")
	if maxf(error.x, error.y) > BASELINE_RELIEF_EPSILON:
		return stop("Solar relief or backwash direction changed with the coast frame: %s" % error)
	print("Quarter-turn error in solar relief and backwash coverage ", error)
	return true

func check_residual_threads() -> bool:
	surface.set_shader_parameter("measure_threads", true)
	for footprint: float in SAND_FOOTPRINTS_M:
		var error := Vector2.ZERO
		var area := Vector2.ZERO
		var peaks := Vector2.ZERO
		var previous: Image
		surface.set_shader_parameter("footprint_m", footprint)
		for step in SUBPIXEL_PAN_STEPS:
			var shift := Vector2(0.67, 0.41) * footprint * (step / 4.0)
			surface.set_shader_parameter("camera_shift_m", shift)
			var frame := await picture(false)
			var stats := coverage_metrics(frame, previous)
			error += stats[0]
			area += stats[1]
			peaks = peaks.max(stats[2])
			previous = frame
		if not valid_coverage(footprint, error, area, peaks): return false
	return true

func coverage_metrics(frame: Image, previous: Image) -> Array[Vector2]:
	var error := Vector2.ZERO
	var area := Vector2.ZERO
	var peaks := Vector2.ZERO
	for y in range(2, FIXTURE_SIZE.y - 2):
		for x in range(2, FIXTURE_SIZE.x - 2):
			var color := linear_sample(frame, x, y)
			error += Vector2(absf(color.r - color.b), absf(color.g - color.b))
			area += Vector2(color.g, color.b)
			if previous != null:
				var before := linear_sample(previous, x, y)
				var point_delta := (color.r - before.r) - (color.b - before.b)
				var filtered_delta := (color.g - before.g) - (color.b - before.b)
				peaks = peaks.max(Vector2(absf(point_delta), absf(filtered_delta)))
	return [error, area, peaks]

func linear_sample(frame: Image, x: int, y: int) -> Color:
	var sample := frame.get_pixel(x, y)
	return sample.srgb_to_linear() if frame.get_format() == Image.FORMAT_RGBA8 else sample

func valid_coverage(footprint: float, error: Vector2, area: Vector2, peaks: Vector2) -> bool:
	if area.y <= 0.0 or error.x <= 0.0: return stop("The terminal droplet reference contains no visible threads.")
	print("Sand footprint ", footprint, " m, filtered/reference area ", area.x / area.y,
			", error filtered/point ", error.y / error.x, ", worst pan error ", peaks)
	if area.x / area.y < 0.50 or area.x / area.y > 1.55: return stop("Filtered coverage lost the reference area.")
	if error.y >= error.x or peaks.y >= peaks.x: return stop("Filtered residual threads failed to stabilize.")
	return true

func stop(reason: String) -> bool:
	push_error(reason)
	quit(1)
	return false
