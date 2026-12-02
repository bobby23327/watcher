extends SceneTree

const STATION_PATH := "res://world/watch_station.tscn"
const EAST_POOL := Vector3(-5.5, -0.12, 31.5)
const CAMERA_OFFSET := Vector3(1.5, 2.1, -1.75)
const FRAME_SIZE := Vector2i(540, 360)
const EAST_RIM := Rect2i(50, 75, 440, 210)
const GALE_MPS := 16.0
const CONNECTED_CLEARANCE_M := Vector2(0.03, 0.05)
const FILL_TIDE_M := 0.8
const EBB_TIDE_M := -0.4
const FILL_STEPS := 20
const FILL_STEP_S := 0.22
const EBB_STEPS := 11
const EBB_STEP_S := 0.83
const COLOR_TOLERANCE := 0.04
const FOAM_LUMINANCE := 0.52
const MIN_WATER_CONTROL_PIXELS := 2000
const MIN_FOAM_CONTROL_PIXELS := 100
const MAX_WATER_GAP_SHARE := 0.05
const MAX_FOAM_GAP_SHARE := 0.12
const OUTPUT := "res://.godot/tide-pool-rendering/"
const RIM_PROFILE_WIDTH := 64
const ISOLATED_CLEARANCE_M := -0.05
const STORM_CREST_ABOVE_SILL_M := 0.5
const MAX_RIM_PIXEL_STEP := 0.15
const MIN_FEATHER_PIXELS := 12
const MIN_ISOLATED_CONTROL_PIXELS := 150
const MIN_INTERMEDIATE_COLOR := 0.02
const FULL_BANK_COVER := 0.98
const MAX_ISOLATED_COVER := 0.005
const PIXEL_STRIDE := 2
const SETTLE_FRAMES := 3
const RIM_SCAN_SHADER := """
shader_type canvas_item;
#include "res://world/weather/tide_pools.gdshaderinc"
uniform vec2 rim_pit;
uniform vec2 rim_bank;
uniform float rim_crest_m;
void fragment() {
	float coverage = tide_pool_ocean_alpha(mix(rim_pit, rim_bank, UV.x), rim_crest_m);
	COLOR = vec4(vec3(coverage), 1.0);
}
"""

var view := SubViewport.new()
var sea: GeometryInstance3D

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("The east rim regression requires a rendering device.")
		return
	setup_station()
	var passed: bool = await check_overtopping()
	view.queue_free()
	await view.tree_exited
	quit(0 if passed else 1)

func check_overtopping() -> bool:
	var material := sea.material_override as ShaderMaterial
	var clearance := advance_to_overtopping(material)
	if not (clearance > CONNECTED_CLEARANCE_M.x and clearance < CONNECTED_CLEARANCE_M.y):
		push_error("Expected a newly overtopped east sill, clearance was %f m." % clearance)
		return false
	var actual: Image = await photo()
	var control: Image = await open_fragment_control(material)
	sea.visible = false
	var bed: Image = await photo()
	if not save_capture(actual, "east-rim-connected"): return false
	if not save_capture(control, "east-rim-connected-control"): return false
	var passed := check_rim(actual, control, bed)
	if passed: passed = await check_isolated_control(material, clearance)
	if passed: passed = await check_isolated_rim(material)
	return passed

func setup_station() -> void:
	view.size = FRAME_SIZE
	view.own_world_3d = true
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(view)
	var eye := Camera3D.new()
	view.add_child(eye)
	eye.fov = 48
	eye.look_at_from_position(EAST_POOL + CAMERA_OFFSET, EAST_POOL, Vector3.UP)
	eye.make_current()
	var station := (load(STATION_PATH) as PackedScene).instantiate()
	view.add_child(station)
	station.process_mode = Node.PROCESS_MODE_DISABLED
	sea = station.get_node("Weather/Sea")
	sea.SetAirVelocity(Vector2.RIGHT * GALE_MPS)
	sea.SetSeaState(Vector2.RIGHT)
	var air := view.find_world_3d().environment
	air.fog_enabled = false
	air.volumetric_fog_enabled = false

func advance_to_overtopping(material: ShaderMaterial) -> float:
	# This deterministic falling-tide phase catches a crest spanning several survey cells.
	sea.SetTideLevel(FILL_TIDE_M)
	for i in FILL_STEPS: sea.call("_process", FILL_STEP_S)
	for i in EBB_STEPS:
		sea.SetTideLevel(EBB_TIDE_M)
		sea.call("_process", EBB_STEP_S)
	var bounds: Vector4 = material.get_shader_parameter("u_CoastBounds")
	var chart: Texture2D = material.get_shader_parameter("u_BarrierMap")
	var uv := (Vector2(EAST_POOL.x, EAST_POOL.z) - Vector2(bounds.x, bounds.y)) / Vector2(bounds.z, bounds.w)
	var sill := chart.get_image().get_pixelv(Vector2i(uv * Vector2(chart.get_size()))).r
	return float(material.get_shader_parameter("u_WaveEnvelope")) - sill

func open_fragment_control(material: ShaderMaterial) -> Image:
	# The vertex support lookup uses the survey dimensions to address its padded grid.
	var surveyed: Texture2D = material.get_shader_parameter("u_BarrierMap")
	material.set_shader_parameter("u_BarrierMap", empty_chart(surveyed))
	var control: Image = await photo()
	material.set_shader_parameter("u_BarrierMap", surveyed)
	return control

func empty_chart(chart: Texture2D) -> ImageTexture:
	var open_coast := Image.create_empty(chart.get_width(), chart.get_height(), false, Image.FORMAT_RGH)
	open_coast.fill(Color.BLACK)
	return ImageTexture.create_from_image(open_coast)

func check_isolated_control(material: ShaderMaterial, clearance: float) -> bool:
	sea.visible = true
	sea.SetTideLevel(float(material.get_shader_parameter("u_TideLevel")) - clearance + ISOLATED_CLEARANCE_M)
	# Force an undamped crest across the dry sill so both renders challenge the fragment cutout directly.
	var support: Texture2D = material.get_shader_parameter("u_PitWaveSupport")
	material.set_shader_parameter("u_PitWaveSupport", empty_chart(support))
	var actual: Image = await photo()
	var forced_open: Image = await open_fragment_control(material)
	material.set_shader_parameter("u_PitWaveSupport", support)
	var differences := 0
	for y in range(EAST_RIM.position.y, EAST_RIM.end.y, PIXEL_STRIDE):
		for x in range(EAST_RIM.position.x, EAST_RIM.end.x, PIXEL_STRIDE):
			if color_distance(actual.get_pixel(x, y), forced_open.get_pixel(x, y)) > COLOR_TOLERANCE:
				differences += 1
	print("Opening the isolated east basin changed %d pixels." % differences)
	if differences < MIN_ISOLATED_CONTROL_PIXELS:
		push_error("The identical-geometry control must visibly reveal waves clipped inside the isolated basin.")
		return false
	return true

func check_isolated_rim(water: ShaderMaterial) -> bool:
	var chart: Texture2D = water.get_shader_parameter("u_BarrierMap")
	var bounds: Vector4 = water.get_shader_parameter("u_CoastBounds")
	var step_m := Vector2(bounds.z, bounds.w) / Vector2(chart.get_size())
	var origin := Vector2(bounds.x, bounds.y)
	var east := Vector2i((Vector2(EAST_POOL.x, EAST_POOL.z) - origin) / step_m)
	var cells := chart.get_image()
	var transect := find_rim(cells, east)
	if transect.is_empty():
		push_error("Expected a surveyed east basin cell adjoining its undammed bank.")
		return false
	var pit := (Vector2(transect[0]) + Vector2(0.5, 0.5)) * step_m + origin
	var bank := (Vector2(transect[1]) + Vector2(0.5, 0.5)) * step_m + origin
	var scan := make_rim_scan(water, pit, bank, cells.get_pixelv(transect[0]).r)
	for frame in SETTLE_FRAMES: await RenderingServer.frame_post_draw
	var profile := scan.get_texture().get_image()
	scan.queue_free()
	return check_profile(profile)

func find_rim(chart: Image, east: Vector2i) -> Array[Vector2i]:
	var sill := chart.get_pixelv(east).r
	var cell := east
	while cell.x + 1 < chart.get_width():
		var pit := chart.get_pixelv(cell)
		if pit.g <= 0.0 or not is_equal_approx(sill, pit.r): return []
		var next_cell := cell + Vector2i.RIGHT
		if chart.get_pixelv(next_cell).g == 0.0:
			return [cell, next_cell]
		cell = next_cell
	return []

func make_rim_scan(water: ShaderMaterial, pit: Vector2, bank: Vector2, sill: float) -> SubViewport:
	var shader := Shader.new()
	shader.code = RIM_SCAN_SHADER
	var surface := ShaderMaterial.new()
	surface.shader = shader
	for property in ["u_CoastBounds", "u_BarrierMap"]:
		surface.set_shader_parameter(property, water.get_shader_parameter(property))
	surface.set_shader_parameter("u_WaveEnvelope", sill + ISOLATED_CLEARANCE_M)
	surface.set_shader_parameter("rim_crest_m", sill + STORM_CREST_ABOVE_SILL_M)
	surface.set_shader_parameter("rim_pit", pit)
	surface.set_shader_parameter("rim_bank", bank)
	var scan := SubViewport.new()
	scan.size = Vector2i(RIM_PROFILE_WIDTH, 4)
	root.add_child(scan)
	var strip := ColorRect.new()
	strip.size = Vector2(scan.size)
	strip.material = surface
	scan.add_child(strip)
	scan.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	return scan

func check_profile(profile: Image) -> bool:
	var interior := 0.0
	var transition := 0
	var worst_step := 0.0
	var previous := 0.0
	for x in profile.get_width():
		var value := profile.get_pixel(x, 1).r
		if x < profile.get_width() / 2: interior = maxf(interior, value)
		if value > MIN_INTERMEDIATE_COLOR and value < FULL_BANK_COVER: transition += 1
		worst_step = maxf(worst_step, absf(value - previous))
		previous = value
	print("Isolated east rim: interior %.3f, bank %.3f, %d transition pixels, maximum step %.3f."
		% [interior, previous, transition, worst_step])
	if interior > MAX_ISOLATED_COVER or previous < FULL_BANK_COVER or transition < MIN_FEATHER_PIXELS or worst_step > MAX_RIM_PIXEL_STEP:
		push_error("A crest must vanish throughout the isolated pit and recover smoothly on the bank.")
		return false
	return true

func photo() -> Image:
	for frame in SETTLE_FRAMES: await RenderingServer.frame_post_draw
	return view.get_texture().get_image()

func save_capture(image: Image, filename: String) -> bool:
	if DirAccess.make_dir_recursive_absolute(OUTPUT) != OK or image.save_png(OUTPUT + filename + ".png") != OK:
		push_error("Could not save east rim capture %s." % filename)
		return false
	return true

func check_rim(actual: Image, control: Image, bed: Image) -> bool:
	var water := 0
	var water_gaps := 0
	var foam := 0
	var foam_gaps := 0
	for y in range(EAST_RIM.position.y, EAST_RIM.end.y, PIXEL_STRIDE):
		for x in range(EAST_RIM.position.x, EAST_RIM.end.x, PIXEL_STRIDE):
			var expected := control.get_pixel(x, y)
			var observed := actual.get_pixel(x, y)
			if color_distance(expected, bed.get_pixel(x, y)) <= COLOR_TOLERANCE: continue
			water += 1
			if color_distance(expected, observed) > COLOR_TOLERANCE: water_gaps += 1
			if expected.get_luminance() < FOAM_LUMINANCE: continue
			foam += 1
			if expected.get_luminance() - observed.get_luminance() > COLOR_TOLERANCE: foam_gaps += 1
	print("East rim water gaps %d/%d, foam gaps %d/%d." % [water_gaps, water, foam_gaps, foam])
	if water < MIN_WATER_CONTROL_PIXELS or foam < MIN_FOAM_CONTROL_PIXELS:
		push_error("The control must show a visible crest and swash over the east rim.")
		return false
	if water_gaps > water * MAX_WATER_GAP_SHARE or foam_gaps > foam * MAX_FOAM_GAP_SHARE:
		push_error("Overtopping clips visible water or swash at the surveyed east rim.")
		return false
	return true

func color_distance(a: Color, b: Color) -> float:
	return maxf(absf(a.r - b.r), maxf(absf(a.g - b.g), absf(a.b - b.b)))

func fail(message: String) -> void:
	push_error(message)
	quit(1)
