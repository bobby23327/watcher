extends SceneTree

const SIDE := 144
const PATCH := 4
const AIM := Vector3(0.0, 0.9, 0.3)
const EYE_RANGE := 4.5
const FRONT_PLATE := 1.5
const BACK_PLATE := 7.5
const MIN_DEPTH_SPAN := 0.05
const MAX_DEPTH_SPAN := 0.5
const CROWN_PLATE_RANGE_M := Vector2(20.0, 45.0)
const TEST_ENERGY := 0.83
const TEST_AGE := 0.86
const MIST_LANE := 2
const MIST_VIEW_HEIGHT_M := 6.0
const MIST_WIND_MPS := 6.0
const TEST_WATER_RISE_M := 1.0
const SURGE_LEAD_LANE := 6
const SURFACE_RETURN_SLOT := 8
const SURGE_VEIL_LANE := 9
const SURGE_LANES := [0, SURGE_LEAD_LANE, 7, SURGE_VEIL_LANE]
const HISTORY_SIDE := 256
const HISTORY_SLOTS := 3
const HISTORY_BANDS := 2
const LANES_PER_SLOT := 10
const CREST_INSTANCE_BASE := HISTORY_SLOTS * LANES_PER_SLOT
const CREST_CAPTURE_SIDE := 480
const CREST_FOCUS_M := Vector3(0.0, 7.0, 4.0)
const CORE_DEPTH_M := 1.25
const BODY_STATIONS := 23
const BODY_SECTORS := 24
const RIM_DROP_COUNT := 180
const FOAM_CARD_COUNT := 2
const QUAD_INDICES := 6
const BODY_VERTICES := BODY_STATIONS * BODY_SECTORS + 2
const SURGE_VIEW_HEIGHT_M := 42.0
const SURGE_INTERVAL_S := 0.10
const SURGE_TAIL_S := 6.7
const SURGE_END_S := 8.4
const SURGE_FORM_AGE_S := 1.88
const SHALLOW_SURGE_AGE_S := 0.85
const SURGE_FALL_AGE_S := 2.9
const CROWN_LANDING_AGE_S := 4.25
const CROWN_LANDING_POINT := Vector3(0.0, 0.0, 2.75)
const ROOT_VIEW_HEIGHT_M := 18.0
const ROOT_WATER_LEVELS_M := [-0.45, -2.6]
const CURTAIN_ROOT_AGE_S := 2.25
const BODY_PROBE_VIEW_HEIGHT_M := 40.0
const BODY_WATERLINE_TOLERANCE_M := 0.25
const NEAR_CROWN_RANGE_M := 32.0
const HANDOFF_CROWN_RANGE_M := 52.0
const DISTANT_CROWN_RANGE_M := 86.0
const CROWN_WIDTH_M := Vector2(3.0, 11.0)
const CROWN_HEIGHT_M := Vector2(2.2, 8.8)
const MAX_CURTAIN_LEAN_DEGREES := 24.0
const MIN_GLANCING_SHIFT_SHARE := 0.13
const CROWN_FALL_PROBE_SECONDS := [2.40, 2.75, 3.10, 3.55, 4.80]
const OVERHEAD_HEIGHT_M := 38.0
const OVERHEAD_VIEW_HEIGHT_M := 28.0
const OVERHEAD_FOCUS_M := Vector3(0.0, 0.0, 6.0)
const MIN_OVERHEAD_SIGNAL := 5.0
const MIN_SEAWARD_SHARE := 0.85
const VEIL_TEST_AGE_S := CROWN_LANDING_AGE_S + 0.85
const VEIL_DEPTH_RANGE_M := Vector2(33.0, 44.0)
const MIN_VEIL_PATCH_SIGNAL := 0.01
const MIN_VEIL_DEPTH_SPAN_M := 0.55
const MAX_ROOT_ROW_DROP := 0.38
const MAX_CHANGE_PER_SAMPLE := 0.18
const SURGE_CAPTURE_PATH := "res://.godot/shore-volume"
const SURGE_CAPTURE_FLAG := "--capture-surge"
const OPTICS_CAPTURE_PATH := "res://.godot/shore-optics-validation/fixture"
const OPTICS_CAPTURE_FLAG := "--capture-optics"
const FILAMENT_SHADER_INPUT := "use_advected_spray_filaments"
const MIST_SCATTER_SHADER_INPUT := "use_spray_mist_scattering"
const FILAMENT_TEST_ATLAS_FRAME := 22.0
const STRIKE_FRAMES := 48
const COLUMN_DURATION_S := Vector2(0.66, 2.10)
const COLUMN_TEST_SEED := 0.36
const FILAMENT_TEST_CAMERA_M := 2.7
const FILAMENT_CONTROL_LIMIT := 0.006
const MIN_FILAMENT_CONTRAST := 0.04
const MIN_FILAMENT_FLOW_CONTRAST := 0.02
const MIST_LIGHT_TEST_HEIGHT_M := 11.0
const MIST_LIGHT_TEST_AGE_S := CROWN_LANDING_AGE_S + 1.05
const MIST_CONTROL_SHIFT_PX := 0.10
const MIN_MIST_LIGHT_SHIFT_PX := 0.32
const MIN_MIST_BACKLIGHT_GAIN := 1.20
const SURGE_SIGNAL := 0.05
const CROWN := Color(0.0, 0.0, 0.97, 5.20)
const DEEP_HEAD_ON := Color(0.03, 0.95, 8.4, 0.0)
const GLANCING := Color(-0.95, 0.40, 8.4, 0.0)
const SHALLOW := Color(0.28, 0.84, 1.2, 0.0)
const MOCK_CHART_HALF_M := 36.0
const MOCK_CHART_WIDTH := 96
const MOCK_CHART_DEPTH := 4
const MOCK_CHART_LAYERS := 6
const MOCK_CHART_BASE_M := -12.0
const MOCK_SECTION_STEP_M := 10.0
const MOCK_DISTANCE_BAND_M := 2.5

class SurgeFrame:
	var mass := 0.0
	var x_moment := 0.0
	var bounds := Rect2i()
	var extent_m := Vector2.ZERO
	var behind_wall := 0.0
	var in_front_of_wall := 0.0

var field := SubViewport.new()
var eye := Camera3D.new()
var spray := MultiMeshInstance3D.new()
var plate := MeshInstance3D.new()
var sun := DirectionalLight3D.new()
var crest_mesh: Mesh


func _initialize() -> void:
	run.call_deferred()


func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("Shore spray needs a Forward+ graphics device.")
		quit(1)
		return
	set_up_field()
	set_up_spray()
	for direction: Vector3 in [Vector3.BACK, Vector3.RIGHT]:
		if not await check_view(direction):
			push_error("Coastal spray failed at camera direction %s." % direction)
			quit(1)
			return
	for probe: Callable in [check_column_normals, check_filament_detail, check_mist_drift, check_surge,
			check_overhead, check_mist_lighting, check_crest_volume, check_water_body_root, check_crown_proportions,
			check_crown_motion]:
		if not await probe.call():
			push_error("Coastal spray regression failed in %s." % probe.get_method())
			quit(1)
			return
	print("Coastal spray passed lighting, history, contact, overhead depth, core parallax and ballistic crest checks.")
	quit()


func set_up_field() -> void:
	field.size = Vector2i(SIDE, SIDE)
	field.world_3d = World3D.new()
	field.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	field.msaa_3d = Viewport.MSAA_DISABLED
	field.use_taa = false
	field.screen_space_aa = Viewport.SCREEN_SPACE_AA_DISABLED
	root.add_child(field)
	eye.cull_mask = 1
	eye.fov = 45.0
	eye.environment = Environment.new()
	eye.environment.background_mode = Environment.BG_COLOR
	eye.environment.ambient_light_source = Environment.AMBIENT_SOURCE_DISABLED
	eye.environment.reflected_light_source = Environment.REFLECTION_SOURCE_DISABLED
	field.add_child(eye)
	sun.light_energy = 0.45
	field.add_child(sun)
	eye.make_current()
	var grey := StandardMaterial3D.new()
	grey.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	grey.albedo_color = Color(0.32, 0.32, 0.32)
	var screen := QuadMesh.new()
	screen.size = Vector2(20, 20)
	plate.mesh = screen
	plate.material_override = grey
	field.add_child(plate)


func set_up_spray() -> void:
	var station := preload("res://world/watch_station.tscn").instantiate() as Node3D
	root.add_child(station)
	var surf := station.get_node("Weather/Sea/Surf") as MultiMeshInstance3D
	crest_mesh = (surf.get_node("SurgeCrests") as MultiMeshInstance3D).multimesh.mesh
	var material := surf.material_override.duplicate() as ShaderMaterial
	var burst := MultiMesh.new()
	burst.transform_format = MultiMesh.TRANSFORM_3D
	burst.use_custom_data = true
	burst.mesh = surf.multimesh.mesh
	burst.instance_count = 1
	burst.set_instance_transform(0, Transform3D.IDENTITY)
	burst.set_instance_custom_data(0, Color(0.0, TEST_ENERGY, 0.0, 0.36))
	material.set_shader_parameter("use_spray_history", false)
	material.set_shader_parameter("use_crest_selection", false)
	material.set_shader_parameter("crest_selection", null)
	material.set_shader_parameter("has_coastal_wind", false)
	material.set_shader_parameter("coastal_wind_field", null)
	material.set_shader_parameter("coastal_spray_history", null)
	material.set_shader_parameter("impact_clock", TEST_AGE)
	material.set_shader_parameter("spray_wind_mps", Vector2.ZERO)
	material.set_shader_parameter("coast_from_world", Transform3D.IDENTITY)
	material.set_shader_parameter("coastal_sky_fill", Vector3(0.73, 0.81, 0.86))
	material.set_shader_parameter("spray_mist_light_direction", Vector3.ZERO)
	spray.multimesh = burst
	spray.custom_aabb = AABB(Vector3(-3, -1, -3), Vector3(6, 9, 6))
	spray.material_override = material
	field.add_child(spray)
	station.queue_free()

func check_view(direction: Vector3) -> bool:
	if direction == Vector3.RIGHT:
		eye.set_orthogonal(3.2, 0.05, 12.0)
	eye.look_at_from_position(AIM + direction * EYE_RANGE, AIM, Vector3.UP)
	sun.look_at_from_position(AIM - direction * EYE_RANGE, AIM, Vector3.UP)
	move_plate(BACK_PLATE)
	spray.hide()
	var bare := await capture()
	var background := bare.get_pixel(SIDE / 2, SIDE / 2).get_luminance()
	spray.show()
	var open := await capture()
	eye.rotate_object_local(Vector3.BACK, PI / 2.0)
	var rolled := await capture()
	eye.look_at_from_position(AIM + direction * EYE_RANGE, AIM, Vector3.UP)
	if not check_mask(open, rolled, background):
		return false
	var patch := brightest_patch(open, background)
	var signal_full := patch_signal(open, patch, background)
	if not await check_sunlight(patch, signal_full, background):
		return false
	return await check_depth(patch, signal_full, background)


func check_column_normals() -> bool:
	var full := spray.material_override as ShaderMaterial
	var half := half_spray_material(full)
	eye.look_at_from_position(AIM + Vector3.BACK * EYE_RANGE, AIM, Vector3.UP)
	plate.hide()
	spray.hide()
	var bare := await capture()
	spray.show()
	var image := Image.create(1, 1, false, Image.FORMAT_RGB8)
	image.fill(Color8(128, 128, 255, 255))
	var flat := ImageTexture.create_from_image(image)
	for material: ShaderMaterial in [full, half]:
		spray.material_override = material
		if not await check_normal_sources(material, bare, flat): return false
	spray.material_override = full
	return true


func half_spray_material(full: ShaderMaterial) -> ShaderMaterial:
	var half := ShaderMaterial.new()
	half.shader = preload("res://world/weather/shore_impact/coastal_spray_half.gdshader")
	for input in half.shader.get_shader_uniform_list():
		var value: Variant = full.get_shader_parameter(input.name)
		if value != null: half.set_shader_parameter(input.name, value)
	return half


func check_normal_sources(material: ShaderMaterial, bare: Image, flat: Texture2D) -> bool:
	var normal := material.get_shader_parameter("spray_normal") as Texture2D
	if normal == null or normal.get_size() != Vector2(1536, 1152): return false
	var sky: Vector3 = material.get_shader_parameter("coastal_sky_fill")
	var contrasts := PackedFloat32Array()
	for light: Vector3 in [Vector3.ZERO, Vector3.LEFT, Vector3.RIGHT]:
		sun.visible = light != Vector3.ZERO
		if sun.visible: sun.look_at_from_position(AIM + light * EYE_RANGE, AIM, Vector3.UP)
		material.set_shader_parameter("coastal_sky_fill", Vector3.ZERO if sun.visible else sky)
		material.set_shader_parameter("spray_normal", flat)
		var planar := await capture()
		material.set_shader_parameter("spray_normal", normal)
		contrasts.append(normal_relief(await capture(), planar, bare))
	material.set_shader_parameter("coastal_sky_fill", sky)
	print("Column normal relief (sky, left, right), %s %s" % [material.shader.resource_path, contrasts])
	return contrasts[0] > 0.004 and contrasts[1] > 0.012 and contrasts[2] > 0.012


func normal_relief(folded: Image, flat: Image, bare: Image) -> float:
	var energy := 0.0
	var difference := 0.0
	for y in SIDE:
		for x in SIDE:
			var planar := flat.get_pixel(x, y).get_luminance()
			difference += absf(folded.get_pixel(x, y).get_luminance() - planar)
			energy += absf(planar - bare.get_pixel(x, y).get_luminance())
	return difference / maxf(energy, 1.0)


func check_filament_detail() -> bool:
	var full := spray.material_override as ShaderMaterial
	var half := half_spray_material(full)
	eye.set_perspective(42.0, 0.05, 20.0)
	eye.look_at_from_position(AIM + Vector3.BACK * FILAMENT_TEST_CAMERA_M, AIM)
	sun.look_at_from_position(AIM + Vector3(0.35, 0.23, 1.0), AIM)
	plate.hide()
	spray.hide()
	var bare := await capture()
	spray.show()
	var passed := true
	for material: ShaderMaterial in [full, half]:
		spray.material_override = material
		passed = await check_filament_flow(material, bare) and passed
	spray.material_override = full
	return passed


func check_filament_flow(material: ShaderMaterial, bare: Image) -> bool:
	var baked_flow := material.get_shader_parameter("spray_flow") as Texture2D
	var age := float(material.get_shader_parameter("impact_clock"))
	var duration := lerpf(COLUMN_DURATION_S.x, COLUMN_DURATION_S.y, TEST_ENERGY) * lerpf(0.81, 1.22, COLUMN_TEST_SEED)
	material.set_shader_parameter("impact_clock", duration * FILAMENT_TEST_ATLAS_FRAME / (STRIKE_FRAMES - 1))
	var neutral := Image.create_empty(1, 1, false, Image.FORMAT_RGBF)
	neutral.fill(Color(0.5, 0.5, 0.0))
	var still_flow := ImageTexture.create_from_image(neutral)
	material.set_shader_parameter(FILAMENT_SHADER_INPUT, false)
	var base := await capture()
	material.set_shader_parameter("spray_flow", still_flow)
	var still_base := await capture()
	material.set_shader_parameter(FILAMENT_SHADER_INPUT, true)
	var still_detail := await capture()
	material.set_shader_parameter("spray_flow", baked_flow)
	var flowing_detail := await capture()
	material.set_shader_parameter("impact_clock", age)
	var control := normal_relief(still_base, base, bare)
	var detail := normal_relief(flowing_detail, base, bare)
	var flow := normal_relief(flowing_detail, still_detail, bare)
	var pass_name := material.shader.resource_path.get_file().get_basename()
	save_optics_frame(base, pass_name + "-filaments-off")
	save_optics_frame(flowing_detail, pass_name + "-filaments-on")
	print("Near filaments %s: control %.4f, detail %.4f, flow contribution %.4f." % [pass_name, control, detail, flow])
	return control < FILAMENT_CONTROL_LIMIT and detail > MIN_FILAMENT_CONTRAST and flow > MIN_FILAMENT_FLOW_CONTRAST


func check_mist_drift() -> bool:
	var material := spray.material_override as ShaderMaterial
	spray.multimesh.set_instance_custom_data(0, Color(0.0, TEST_ENERGY, MIST_LANE, 0.36))
	plate.hide()
	eye.set_orthogonal(MIST_VIEW_HEIGHT_M, 0.05, 12.0)
	eye.look_at_from_position(Vector3(0.0, 0.6, EYE_RANGE), Vector3(0.0, 0.6, 0.0), Vector3.UP)
	spray.hide()
	var bare := await capture()
	spray.show()
	material.set_shader_parameter("swell_shelter_domain", Vector4.ZERO)
	material.set_shader_parameter("offshore_rise_m", 0.0)
	material.set_shader_parameter("fft_sea_gains", Vector2.RIGHT)
	material.set_shader_parameter("fft_sea_field", uniform_sea_height(-2.0))
	var low := mist_moments(await capture(), bare)
	material.set_shader_parameter("fft_sea_field", uniform_sea_height(-1.0))
	var clear := mist_moments(await capture(), bare)
	material.set_shader_parameter("spray_wind_mps", Vector2.RIGHT * MIST_WIND_MPS)
	var wind := mist_moments(await capture(), bare)
	material.set_shader_parameter("fft_sea_field", uniform_sea_height(TEST_WATER_RISE_M))
	var covered := mist_moments(await capture(), bare)
	var shelf := await retained_mist_mass(material, bare)
	if minf(low.z, minf(clear.z, wind.z)) < 1.0: return false
	var rise_m := (low.y / low.z - clear.y / clear.z) * MIST_VIEW_HEIGHT_M / SIDE
	var drift_m := (wind.x / wind.z - clear.x / clear.z) * MIST_VIEW_HEIGHT_M / SIDE
	print("Released mist movement above two troughs %.3f m, downwind %.3f m, covered signal %.3f." % [rise_m, drift_m, covered.z / wind.z])
	return absf(rise_m) < 0.05 and drift_m > 0.45 and covered.z < 0.20 * wind.z and absf(shelf - covered.z) < 0.01 * wind.z


func retained_mist_mass(material: ShaderMaterial, bare: Image) -> float:
	var held := Image.create(2, 2, false, Image.FORMAT_RGBAH)
	held.fill(Color(TEST_WATER_RISE_M, 1.0, TEST_WATER_RISE_M, 1.0))
	material.set_shader_parameter("fft_sea_field", uniform_sea_height(-2.0))
	material.set_shader_parameter("shore_backwash", ImageTexture.create_from_image(held))
	material.set_shader_parameter("shore_backwash_grid", Vector4(0.01, 0.01, 0.5, 0.5))
	var mass := mist_moments(await capture(), bare).z
	material.set_shader_parameter("shore_backwash_grid", Vector4.ZERO)
	material.set_shader_parameter("shore_backwash", null)
	return mass


func uniform_sea_height(height_m: float) -> ImageTexture:
	var field_image := Image.create(2, 2, false, Image.FORMAT_RGBAF)
	field_image.fill(Color(0.0, height_m, 0.0, 1.0))
	return ImageTexture.create_from_image(field_image)


func mist_moments(frame: Image, bare: Image) -> Vector3:
	var moments := Vector3.ZERO
	for y in SIDE:
		for x in SIDE:
			var delta := frame.get_pixel(x, y).get_luminance() - bare.get_pixel(x, y).get_luminance()
			moments += Vector3(x, y, 1.0) * maxf(delta, 0.0)
	return moments


func check_surge() -> bool:
	eye.set_orthogonal(SURGE_VIEW_HEIGHT_M, 0.05, 64.0)
	var aim := Vector3(0.0, 13.0, 0.0)
	eye.look_at_from_position(aim + Vector3.BACK * 32.0, aim)
	spray.hide()
	var bare := await capture()
	spray.show()
	var material := spray.material_override as ShaderMaterial
	set_surge_environment(material)
	var lifetime := await check_surge_lifetime(bare)
	var forms := await check_surge_forms(bare)
	var overlap := await check_overlap(bare)
	var wall := await check_surge_wall(bare)
	var contact := await check_crown_contact()
	var feather := await check_surge_root()
	return lifetime and forms and overlap and wall and contact and feather


func check_crown_contact() -> bool:
	set_surge_environment(spray.material_override as ShaderMaterial)
	set_surge_history([CROWN], [DEEP_HEAD_ON], [SURGE_LEAD_LANE])
	eye.set_orthogonal(14.0, 0.05, 64.0)
	var aim := Vector3(0, 5, 0)
	eye.look_at_from_position(aim + Vector3.BACK * 32.0, aim)
	plate.show()
	move_plate(CROWN_PLATE_RANGE_M.y)
	spray.hide()
	var bare := await capture()
	var background := bare.get_pixel(SIDE / 2, SIDE / 2).get_luminance()
	spray.show()
	var open := await surge_at(SURGE_FORM_AGE_S)
	var patch := brightest_patch(open, background)
	var full := patch_signal(open, patch, background)
	var blocked := await sample_at(CROWN_PLATE_RANGE_M.x, patch, background)
	var first := await depth_at_fraction(0.20, full, patch, background, CROWN_PLATE_RANGE_M)
	var last := await depth_at_fraction(0.80, full, patch, background, CROWN_PLATE_RANGE_M)
	plate.hide()
	print("Dense crown at opaque rock: open %.3f, blocked %.3f, 20–80%% over %.3f m." % [full, blocked, last - first])
	return full > 0.10 and absf(blocked) < 0.01 and last - first > 0.35


func set_surge_environment(material: ShaderMaterial) -> void:
	material.set_shader_parameter("use_spray_history", true)
	material.set_shader_parameter("rock_chart", Vector4.ZERO)
	material.set_shader_parameter("coastal_grid", Vector4.ZERO)
	material.set_shader_parameter("u_TideLevel", 0.0)
	material.set_shader_parameter("offshore_rise_m", 0.0)
	material.set_shader_parameter("fft_sea_gains", Vector2.ZERO)
	material.set_shader_parameter("particle_wave_gain", 0.0)
	material.set_shader_parameter("cross_sea_primary", Vector4.ZERO)
	material.set_shader_parameter("spray_wind_mps", Vector2.ZERO)
	material.set_shader_parameter("spray_activity", 1.0)


func check_crest_volume() -> bool:
	var material := spray.material_override as ShaderMaterial
	set_surge_environment(material)
	field.size = Vector2i.ONE * CREST_CAPTURE_SIDE
	eye.set_orthogonal(18.0, 0.05, 120.0)
	eye.look_at_from_position(CREST_FOCUS_M + Vector3(8, 6, 8), CREST_FOCUS_M)
	material.set_shader_parameter("coastal_sky_fill", Vector3(0.72, 0.82, 0.90))
	plate.hide()
	spray.hide()
	var bare := await capture()
	spray.show()
	set_surge_history([CROWN], [DEEP_HEAD_ON], [SURGE_LEAD_LANE])
	material.set_shader_parameter("surge_core_depth_m", 0.0)
	var flat := await surge_at(SURGE_FORM_AGE_S)
	material.set_shader_parameter("surge_core_depth_m", CORE_DEPTH_M)
	var folded := await capture()
	var core := changed_crest_pixels(folded, flat)
	save_optics_frame(flat, "crest-core-flat")
	save_optics_frame(folded, "crest-core-parallax")
	var drops := await check_rim_geometry(bare)
	print("Oblique water core shifted %d pixels." % core)
	return core > 100 and drops


func check_rim_geometry(bare: Image) -> bool:
	var sheet := spray.multimesh.mesh
	set_surge_history([CROWN], [DEEP_HEAD_ON], [CREST_INSTANCE_BASE])
	var body := water_body_mesh()
	if not check_closed_body(body): return false
	spray.multimesh.mesh = body
	var water := await surge_at(SURGE_FORM_AGE_S)
	var indices: PackedInt32Array = crest_mesh.surface_get_arrays(0)[Mesh.ARRAY_INDEX]
	var cards_start := indices.size() - FOAM_CARD_COUNT * QUAD_INDICES
	spray.multimesh.mesh = crest_index_slice(0, cards_start)
	var detached := changed_crest_pixels(await capture(), water, bare)
	spray.multimesh.mesh = crest_mesh
	save_optics_frame(await capture(), "crest-body-and-drops")
	var cards := await check_foam_cards(cards_start, bare)
	var split := await check_native_core_split(sheet)
	spray.multimesh.mesh = body
	var views := await check_water_body_views(bare)
	eye.look_at_from_position(CREST_FOCUS_M + Vector3(0, 8, 68), CREST_FOCUS_M)
	var distant := changed_crest_pixels(await capture(), bare)
	spray.multimesh.mesh = sheet
	print("Detached ballistic pixels %d, water geometry beyond 64 m %d." % [detached, distant])
	return detached > 30 and distant == 0 and split and views and cards


func water_body_mesh() -> Mesh:
	var indices: PackedInt32Array = crest_mesh.surface_get_arrays(0)[Mesh.ARRAY_INDEX]
	# D3D12 uses a compact 14x14 breaker hull while Vulkan keeps 23x24; rim drops and foam cards trail the hull.
	var body_end := indices.size() - (RIM_DROP_COUNT + FOAM_CARD_COUNT) * QUAD_INDICES
	return crest_index_slice(0, body_end)


func crest_index_slice(first: int, end: int) -> Mesh:
	var arrays := crest_mesh.surface_get_arrays(0)
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	arrays[Mesh.ARRAY_INDEX] = indices.slice(first, end)
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


func check_foam_cards(first: int, bare: Image) -> bool:
	var previous := eye.global_transform
	var passed := true
	var face_layers := PackedInt32Array()
	for direction: Vector3 in [Vector3.BACK, Vector3.RIGHT]:
		eye.look_at_from_position(CREST_FOCUS_M + direction * 25.0, CREST_FOCUS_M)
		var centers := PackedFloat32Array()
		var layers := PackedInt32Array()
		for card in FOAM_CARD_COUNT:
			var start := first + card * QUAD_INDICES
			spray.multimesh.mesh = crest_index_slice(start, start + QUAD_INDICES)
			var frame := measure_surge(await capture(), bare)
			passed = passed and frame.mass > 1.0 and frame.bounds.get_area() > 25
			centers.append(frame.x_moment / maxf(0.001, frame.mass))
			layers.append(await visible_foam_layer(bare))
		if face_layers.is_empty(): face_layers = layers
		print("Foam cards at %s: centers %s px, texture layers %s." % [direction, centers, layers])
		passed = passed and layers == face_layers and not layers.has(-1) and layers[0] != layers[1]
		passed = passed and absf(centers[0] - centers[1]) > 1.0
	eye.global_transform = previous
	return passed


func visible_foam_layer(bare: Image) -> int:
	var material := spray.material_override as ShaderMaterial
	var library := material.get_shader_parameter("crest_lace_variants") as TextureLayered
	var visible := PackedInt32Array()
	for active in library.get_layers():
		var images: Array[Image] = []
		for layer in library.get_layers():
			var swatch := Image.create_empty(4, 4, false, Image.FORMAT_RGBA8)
			swatch.fill(Color.WHITE if layer == active else Color.TRANSPARENT)
			images.append(swatch)
		var mask := Texture2DArray.new()
		assert(mask.create_from_images(images) == OK)
		material.set_shader_parameter("crest_lace_variants", mask)
		if changed_crest_pixels(await capture(), bare) > 25: visible.append(active)
	material.set_shader_parameter("crest_lace_variants", library)
	return visible[0] if visible.size() == 1 else -1


func check_water_body_root() -> bool:
	var material := spray.material_override as ShaderMaterial
	set_surge_environment(material)
	material.set_shader_parameter("fft_sea_gains", Vector2.RIGHT)
	var sheet := spray.multimesh.mesh
	spray.multimesh.mesh = water_body_mesh()
	set_surge_history([CROWN], [DEEP_HEAD_ON], [CREST_INSTANCE_BASE])
	eye.set_orthogonal(BODY_PROBE_VIEW_HEIGHT_M, 0.05, 120.0)
	var aim := Vector3(0.0, 13.0, 0.0)
	eye.look_at_from_position(aim + Vector3.BACK * 32.0, aim)
	var water := add_root_test_water()
	var erupting := await check_body_waterline(water, material, SURGE_FORM_AGE_S)
	var falling := await check_body_waterline(water, material, SURGE_FALL_AGE_S)
	water.queue_free()
	spray.multimesh.mesh = sheet
	return erupting and falling


func add_root_test_water() -> MeshInstance3D:
	var water := MeshInstance3D.new()
	var mesh := BoxMesh.new()
	mesh.size = Vector3.ONE * BODY_PROBE_VIEW_HEIGHT_M
	var material := StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.albedo_color = Color(0.04, 0.24, 0.30)
	water.mesh = mesh
	water.material_override = material
	field.add_child(water)
	return water


func check_body_waterline(water: MeshInstance3D, material: ShaderMaterial, age: float) -> bool:
	var metrics := PackedVector3Array()
	for level: float in ROOT_WATER_LEVELS_M:
		water.position.y = level - BODY_PROBE_VIEW_HEIGHT_M * 0.5
		material.set_shader_parameter("fft_sea_field", uniform_sea_height(level))
		spray.hide()
		var bare := await capture()
		spray.show()
		var image := await surge_at(age)
		var bounds := measure_surge(image, bare).bounds
		var sea_row := eye.unproject_position(Vector3(0.0, level, 0.0)).y
		var meters_per_pixel := eye.size / image.get_height()
		var gap := (sea_row - bounds.end.y) * meters_per_pixel
		var density := root_band_signal(image, bare, roundi(sea_row), roundi(1.0 / meters_per_pixel))
		print("Closed water at %.2fs and sea level %.2fm: root gap %.2fm, bottom metre signal %.2f." % [age, level, gap, density])
		save_optics_frame(image, "body-root-%.2f-%.2f" % [age, level])
		if not bounds.has_area(): return false
		metrics.append(Vector3(gap, bounds.position.y * meters_per_pixel, density))
	return maxf(metrics[0].x, metrics[1].x) <= BODY_WATERLINE_TOLERANCE_M \
		and absf(metrics[0].y - metrics[1].y) <= BODY_WATERLINE_TOLERANCE_M \
		and metrics[1].z > 0.0 and metrics[1].z < 0.45 * metrics[0].z


func root_band_signal(frame: Image, bare: Image, water_row: int, rows: int) -> float:
	var total := 0.0
	for y in range(water_row - rows, water_row):
		for x in frame.get_width():
			total += absf(frame.get_pixel(x, y).get_luminance() - bare.get_pixel(x, y).get_luminance())
	return total


func check_crown_proportions() -> bool:
	set_surge_environment(spray.material_override as ShaderMaterial)
	var sheet := spray.multimesh.mesh
	var body := water_body_mesh()
	var near := await crown_extent(body, CREST_INSTANCE_BASE, NEAR_CROWN_RANGE_M, "proportion-near-body")
	var handoff := await crown_extent(body, CREST_INSTANCE_BASE, HANDOFF_CROWN_RANGE_M, "proportion-handoff-body")
	var distant := await crown_extent(sheet, SURGE_LEAD_LANE, DISTANT_CROWN_RANGE_M, "proportion-distant-sheet")
	print("Crown width and height: near body %s m, handoff body %s m, distant sheet %s m." % [near, handoff, distant])
	return [near, handoff, distant].all(func(size: Vector2) -> bool:
		return size.x >= CROWN_WIDTH_M.x and size.x <= CROWN_WIDTH_M.y and size.y >= CROWN_HEIGHT_M.x and size.y <= CROWN_HEIGHT_M.y)


func crown_extent(mesh: Mesh, lane: int, range_m: float, label: String) -> Vector2:
	eye.set_orthogonal(BODY_PROBE_VIEW_HEIGHT_M, 0.05, 120.0)
	var aim := Vector3(0.0, 13.0, 0.0)
	eye.look_at_from_position(aim + Vector3.BACK * range_m, aim)
	spray.multimesh.mesh = mesh
	set_surge_history([CROWN], [DEEP_HEAD_ON], [lane])
	spray.hide()
	var bare := await capture()
	spray.show()
	var frame := await surge_at(SURGE_FORM_AGE_S)
	save_optics_frame(frame, label)
	return measure_surge(frame, bare).extent_m


func check_crown_motion() -> bool:
	var upright := await check_upright_curtain()
	var fall := await check_crown_fall()
	return upright and fall


func check_upright_curtain() -> bool:
	set_surge_environment(spray.material_override as ShaderMaterial)
	plate.hide()
	eye.set_orthogonal(32.0, 0.05, 120.0)
	set_surge_history([CROWN], [DEEP_HEAD_ON], [SURGE_LEAD_LANE])
	var aim := Vector3(1.0, 6.0, 1.5)
	var passed := true
	for direction: Vector3 in [Vector3.BACK, Vector3.RIGHT]:
		eye.look_at_from_position(aim + direction * DISTANT_CROWN_RANGE_M, aim)
		spray.hide()
		var bare := await capture()
		spray.show()
		var image := await surge_at(SURGE_FORM_AGE_S)
		var bounds := measure_surge(image, bare).bounds
		if bounds.size.y < 20: return false
		var upper := curtain_centroid(image, bare, bounds, Vector2(0.15, 0.34))
		var lower := curtain_centroid(image, bare, bounds, Vector2(0.61, 0.80))
		var lean := rad_to_deg(atan2(absf(upper - lower), 0.46 * bounds.size.y))
		print("Distant curtain at %s leans %.1f degrees." % [direction, lean])
		save_optics_frame(image, "curtain-axis-" + str(int(direction.x)))
		passed = passed and lean <= MAX_CURTAIN_LEAN_DEGREES
	return passed


func curtain_centroid(image: Image, bare: Image, bounds: Rect2i, band: Vector2) -> float:
	var mass := 0.0
	var moment := 0.0
	for y in range(bounds.position.y + int(band.x * bounds.size.y), bounds.position.y + int(band.y * bounds.size.y)):
		for x in range(bounds.position.x, bounds.end.x):
			var contrast := absf(image.get_pixel(x, y).get_luminance() - bare.get_pixel(x, y).get_luminance())
			mass += contrast
			moment += x * contrast
	return moment / maxf(mass, 0.001)


func check_crown_fall() -> bool:
	set_surge_environment(spray.material_override as ShaderMaterial)
	eye.set_orthogonal(24.0, 0.05, 120.0)
	var aim := Vector3(0.0, 8.0, 0.0)
	eye.look_at_from_position(aim + Vector3.BACK * NEAR_CROWN_RANGE_M, aim)
	var sheet := spray.multimesh.mesh
	spray.multimesh.mesh = water_body_mesh()
	set_surge_history([CROWN], [DEEP_HEAD_ON], [CREST_INSTANCE_BASE])
	spray.hide()
	var bare := await capture()
	spray.show()
	var heights := PackedFloat32Array()
	var rolling_pixels := 0
	for age: float in CROWN_FALL_PROBE_SECONDS:
		var image := await surge_at(age)
		var bounds := measure_surge(image, bare).bounds
		var sea_row := eye.unproject_position(Vector3.ZERO).y
		heights.append((sea_row - bounds.position.y) * eye.size / image.get_height() if bounds.has_area() else 0.0)
		if age == CROWN_FALL_PROBE_SECONDS[2]: rolling_pixels = await compare_held_crown(image)
		save_optics_frame(image, "crown-fall-%.2f" % age)
	spray.multimesh.mesh = sheet
	print("Closed crest height through the fall: %s m." % [heights])
	var first_drop := heights[0] - heights[1]
	var next_drop := heights[1] - heights[2]
	return first_drop > 0.2 and next_drop > first_drop + 0.85 and heights[3] < 0.45 * heights[0] and heights[4] == 0.0 and rolling_pixels > 100


func compare_held_crown(rolling: Image) -> int:
	# Hold the last possible apex in every variant. A rigidly translated crest gives the same image.
	var material := spray.material_override as ShaderMaterial
	var atlas := material.get_shader_parameter("surge_body") as Texture2D
	var held := atlas.get_image()
	for base in range(0, held.get_height(), STRIKE_FRAMES):
		var apex_row := 0
		var top := 1.0
		for row in STRIKE_FRAMES:
			for vertex in BODY_VERTICES:
				var v := held.get_pixel(vertex, base + row).g
				if v < top:
					top = v
					apex_row = row
		var apex := held.get_region(Rect2i(0, base + apex_row, held.get_width(), 1))
		for row in range(apex_row + 1, STRIKE_FRAMES):
			held.blit_rect(apex, Rect2i(Vector2i.ZERO, apex.get_size()), Vector2i(0, base + row))
	material.set_shader_parameter("surge_body", ImageTexture.create_from_image(held))
	var changed := changed_crest_pixels(rolling, await capture())
	material.set_shader_parameter("surge_body", atlas)
	print("Evolving fall differs from a held crest in %d pixels." % changed)
	return changed


func check_closed_body(mesh: Mesh) -> bool:
	var material := spray.material_override as ShaderMaterial
	var atlas: Texture2D = material.get_shader_parameter("surge_body")
	var data := atlas.get_image()
	var indices: PackedInt32Array = mesh.surface_get_arrays(0)[Mesh.ARRAY_INDEX]
	var edges := {}
	var volume := 0.0
	for tri in range(0, indices.size(), 3):
		var face := PackedVector3Array()
		for corner in 3:
			var a := indices[tri + corner]
			var b := indices[tri + (corner + 1) % 3]
			var edge := Vector2i(mini(a,b), maxi(a,b))
			edges[edge] = edges.get(edge, 0) + (1 if a < b else -1)
			var p := data.get_pixel(a, 22)
			face.append(Vector3(p.r, -p.g, p.b))
		volume += face[0].dot(face[1].cross(face[2])) / 6.0
	print("Closed water mesh has %d faces, normalized enclosed volume %.4f." % [indices.size()/3, absf(volume)])
	return edges.size() == indices.size()/2 and edges.values().all(func(balance: int) -> bool: return balance == 0) and absf(volume) > 0.01


func check_water_body_views(bare: Image) -> bool:
	eye.set_orthogonal(35.0, 0.05, 120.0)
	var center := Vector3(2.0, 12.0, 5.0)
	var passed := true
	for direction: Vector3 in [Vector3.BACK, Vector3.RIGHT, Vector3.UP, Vector3.FORWARD]:
		var up := Vector3.FORWARD if direction == Vector3.UP else Vector3.UP
		eye.look_at_from_position(center + direction * 25.0, center, up)
		var sample := await capture()
		var area := changed_crest_pixels(sample, bare)
		var view_name := "overhead" if direction == Vector3.UP else ("side" if direction == Vector3.RIGHT else ("back" if direction == Vector3.FORWARD else "front"))
		save_optics_frame(sample, "water-body-" + view_name)
		print("Water body %s silhouette %d pixels." % [view_name, area])
		passed = passed and area > 650
	return passed


func check_native_core_split(sheet: Mesh) -> bool:
	var material := spray.material_override as ShaderMaterial
	var at := eye.global_position
	material.set_shader_parameter("native_crest_observer", Vector4(at.x, at.y, at.z, 1))
	var half := half_spray_material(material)
	spray.multimesh.mesh = sheet
	spray.material_override = half
	set_surge_history([CROWN], [DEEP_HEAD_ON], [SURGE_LEAD_LANE])
	var fringe := await capture()
	half.set_shader_parameter("native_crest_observer", Vector4.ZERO)
	var transferred := changed_crest_pixels(fringe, await capture())
	material.set_shader_parameter("native_crest_observer", Vector4.ZERO)
	spray.material_override = material
	set_surge_history([CROWN], [DEEP_HEAD_ON], [CREST_INSTANCE_BASE])
	spray.multimesh.mesh = crest_mesh
	print("Half-resolution fringe handed %d dense pixels to the native water body." % transferred)
	return transferred > 100


func changed_crest_pixels(a: Image, b: Image, background: Image = null) -> int:
	var changed := 0
	for y in a.get_height():
		for x in a.get_width():
			var before := b.get_pixel(x, y).get_luminance()
			if background != null and absf(before - background.get_pixel(x, y).get_luminance()) > 0.018: continue
			if absf(a.get_pixel(x, y).get_luminance() - before) > 0.018:
				changed += 1
	return changed


func set_surge_history(contacts: Array[Color], shores: Array[Color], lanes: Array = SURGE_LANES) -> void:
	var history := Image.create_empty(HISTORY_SIDE, HISTORY_SIDE * HISTORY_SLOTS * (HISTORY_BANDS + 2), false, Image.FORMAT_RGBAF)
	var pixel := HISTORY_SIDE / 2
	var slot_stride := HISTORY_SIDE * HISTORY_BANDS
	spray.multimesh.instance_count = contacts.size() * lanes.size()
	for slot in contacts.size():
		var row := pixel + slot * slot_stride
		history.set_pixel(pixel, row, contacts[slot])
		history.set_pixel(pixel, row + HISTORY_SIDE, shores[slot])
		if SURGE_VEIL_LANE in lanes:
			var landing_row := pixel + HISTORY_SIDE * (HISTORY_SLOTS * (HISTORY_BANDS + 1) + slot)
			var point := CROWN_LANDING_POINT
			history.set_pixel(pixel, landing_row, Color(point.x, point.y, point.z, contacts[slot].r + CROWN_LANDING_AGE_S))
		for lane_index in lanes.size():
			var instance := slot * lanes.size() + lane_index
			spray.multimesh.set_instance_transform(instance, Transform3D.IDENTITY)
			var lane: int = lanes[lane_index]
			var key := CREST_INSTANCE_BASE + slot if lane == CREST_INSTANCE_BASE else slot * LANES_PER_SLOT + lane
			spray.multimesh.set_instance_custom_data(instance, Color(0.0, 0.0, key, 0.0))
	var material := spray.material_override as ShaderMaterial
	material.set_shader_parameter("coastal_spray_history", ImageTexture.create_from_image(history))


func surge_at(age: float) -> Image:
	var material := spray.material_override as ShaderMaterial
	material.set_shader_parameter("impact_clock", age)
	return await capture()


func save_surge_frame(frame: Image, label: String) -> void:
	save_frame(frame, label, SURGE_CAPTURE_PATH, SURGE_CAPTURE_FLAG)


func save_optics_frame(frame: Image, label: String) -> void:
	save_frame(frame, label, OPTICS_CAPTURE_PATH, OPTICS_CAPTURE_FLAG)


func save_frame(frame: Image, label: String, folder: String, flag: String) -> void:
	if not OS.get_cmdline_user_args().has(flag): return
	var error := DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(folder))
	assert(error == OK)
	error = frame.save_png(folder.path_join(label + ".png"))
	assert(error == OK)


func measure_surge(frame: Image, bare: Image, wall_pixel: int = -1) -> SurgeFrame:
	var result := SurgeFrame.new()
	var low := frame.get_size()
	var high := -Vector2i.ONE
	for y in frame.get_height():
		for x in frame.get_width():
			var contrast := absf(frame.get_pixel(x, y).get_luminance() - bare.get_pixel(x, y).get_luminance())
			result.mass += contrast
			result.x_moment += contrast * (x + 0.5)
			if wall_pixel >= 0:
				if x + 2 < wall_pixel: result.behind_wall += contrast
				if x > wall_pixel + 3: result.in_front_of_wall += contrast
			if contrast > SURGE_SIGNAL:
				low = low.min(Vector2i(x, y))
				high = high.max(Vector2i(x, y))
	result.bounds = Rect2i(low, (high - low + Vector2i.ONE).max(Vector2i.ZERO))
	result.extent_m = Vector2(result.bounds.size) * eye.size / frame.get_height()
	return result


func check_surge_lifetime(bare: Image) -> bool:
	set_surge_history([CROWN], [DEEP_HEAD_ON])
	var trace := PackedFloat32Array()
	var peak := 0.0
	var peak_frame: Image
	var largest_step := Vector2.ZERO
	var tail_step := roundi(SURGE_TAIL_S / SURGE_INTERVAL_S)
	for step in roundi(SURGE_END_S / SURGE_INTERVAL_S) + 1:
		var frame := await surge_at(step * SURGE_INTERVAL_S)
		var mass := measure_surge(frame, bare).mass
		if not trace.is_empty():
			var change := mass - trace[-1]
			largest_step = largest_step.max(Vector2(change, -change))
		if step == tail_step: save_surge_frame(frame, "settled-haze")
		if mass > peak:
			peak = mass
			peak_frame = frame
		trace.append(mass)
	if peak_frame != null: save_surge_frame(peak_frame, "peak")
	var haze := trace[tail_step]
	var jump := largest_step / maxf(peak, 0.001)
	print("Storm whitewater signal: peak %.3f, largest rise and fall / %.2fs %.1f%% and %.1f%%, haze at %.1fs %.3f, final %.3f."
			% [peak, SURGE_INTERVAL_S, jump.x * 100.0, jump.y * 100.0, SURGE_TAIL_S, haze, trace[-1]])
	return peak > 10.0 and trace[0] < 0.01 and trace[3] < 0.55 * peak \
			and haze > 0.035 and haze < 0.18 * peak and trace[-1] < 0.01 \
			and maxf(jump.x, jump.y) < MAX_CHANGE_PER_SAMPLE


func check_surge_forms(bare: Image) -> bool:
	set_surge_history([CROWN], [DEEP_HEAD_ON])
	var crown := measure_surge(await surge_at(SURGE_FORM_AGE_S), bare)
	set_surge_history([CROWN], [GLANCING])
	var slant_frame := await surge_at(SURGE_FORM_AGE_S)
	var slant := measure_surge(slant_frame, bare)
	save_surge_frame(slant_frame, "glancing-sheet")
	set_surge_history([Color(0.0, 0.0, CROWN.b, 2.0)], [SHALLOW])
	var runout_frame := await surge_at(SHALLOW_SURGE_AGE_S)
	var runout := measure_surge(runout_frame, bare)
	save_surge_frame(runout_frame, "shallow-runout")
	var shift := absf(crown.x_moment / maxf(crown.mass, 0.001) - slant.x_moment / maxf(slant.mass, 0.001))
	print("Crown %s, glancing sheet %s, shallow runout %s, glancing centroid shift %.2f px."
			% [crown.extent_m, slant.extent_m, runout.extent_m, shift])
	return crown.extent_m.x >= CROWN_WIDTH_M.x and crown.extent_m.x <= CROWN_WIDTH_M.y and crown.extent_m.y >= CROWN_HEIGHT_M.x \
			and slant.extent_m.y > 2.5 and shift > MIN_GLANCING_SHIFT_SHARE * crown.bounds.size.x and runout.mass > 3.0 \
			and crown.extent_m.y > 1.75 * runout.extent_m.y


func check_overlap(bare: Image) -> bool:
	var delayed := Color(1.75, 0.0, 0.88, 4.1)
	set_surge_history([CROWN], [DEEP_HEAD_ON])
	var first := measure_surge(await surge_at(SURGE_FORM_AGE_S), bare)
	set_surge_history([delayed], [GLANCING])
	var second := measure_surge(await surge_at(SURGE_FORM_AGE_S), bare)
	set_surge_history([CROWN, delayed], [DEEP_HEAD_ON, GLANCING])
	var both := measure_surge(await surge_at(SURGE_FORM_AGE_S), bare)
	print("Same-cell consecutive strikes signal: first %.3f, second %.3f, both %.3f."
			% [first.mass, second.mass, both.mass])
	return second.mass > 1.0 and both.mass > first.mass + 0.5 \
			and both.extent_m.y >= first.extent_m.y and both.extent_m.y > second.extent_m.y


func check_surge_wall(bare: Image) -> bool:
	set_surge_history([CROWN], [DEEP_HEAD_ON])
	var frame := await surge_at(SURGE_FALL_AGE_S)
	var open := measure_surge(frame, bare)
	var wall_pixel := roundi(open.x_moment / maxf(open.mass, 0.001))
	var before := measure_surge(frame, bare, wall_pixel)
	if minf(before.behind_wall, before.in_front_of_wall) < 4.0: return false
	save_surge_frame(frame, "falling-open")
	var full := spray.material_override as ShaderMaterial
	var wall_x := (float(wall_pixel) / SIDE - 0.5) * SURGE_VIEW_HEIGHT_M
	bind_mock_cliff(full, wall_x)
	var half := half_spray_material(full)
	var passed := true
	for material: ShaderMaterial in [full, half]:
		spray.material_override = material
		var clipped_frame := await capture()
		var clipped := measure_surge(clipped_frame, bare, wall_pixel)
		save_surge_frame(clipped_frame, "wall-" + material.shader.resource_path.get_file().get_basename())
		print("Falling surge at virtual cliff, %s: inland %.4f → %.4f, seaward %.2f → %.2f."
				% [material.shader.resource_path, before.behind_wall, clipped.behind_wall,
					before.in_front_of_wall, clipped.in_front_of_wall])
		passed = passed and clipped.behind_wall <= 0.025 and clipped.in_front_of_wall >= 0.60 * before.in_front_of_wall
	spray.material_override = full
	return passed


func check_surge_root() -> bool:
	eye.set_orthogonal(ROOT_VIEW_HEIGHT_M, 0.05, 64.0)
	var aim := Vector3(0.0, 4.5, 0.0)
	eye.look_at_from_position(aim + Vector3.BACK * 32.0, aim)
	spray.hide()
	var bare := await capture()
	spray.show()
	var full := spray.material_override as ShaderMaterial
	set_surge_environment(full)
	set_surge_history([CROWN], [DEEP_HEAD_ON], [SURGE_LEAD_LANE])
	var passed := true
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		var result := await check_root_contact(material, bare)
		passed = passed and result
	spray.material_override = full
	return passed


func check_root_contact(material: ShaderMaterial, bare: Image) -> bool:
	material.set_shader_parameter("fft_sea_gains", Vector2.RIGHT)
	var samples: Array[Vector3] = []
	for water_level: float in ROOT_WATER_LEVELS_M:
		material.set_shader_parameter("fft_sea_field", uniform_sea_height(water_level))
		var frame := await surge_at(CURTAIN_ROOT_AGE_S)
		samples.append(root_and_sheet_signal(frame, bare))
		save_surge_frame(frame, "root-%s-%.2f" % [material.shader.resource_path.get_file().get_basename(), water_level])
	var before := samples[0]
	var after := samples[1]
	var row_drop := (SIDE / ROOT_VIEW_HEIGHT_M) * after.z / maxf(after.x, 0.001)
	print("Whitewater at two wave heights, %s: root %.3f -> %.3f, sheet %.3f -> %.3f, exposed row drop %.1f%%."
			% [material.shader.resource_path, before.x, after.x, before.y, after.y, row_drop * 100.0])
	return before.x > 0.1 and after.x < 0.75 * before.x \
			and before.y > 3.0 and absf(after.y - before.y) < 0.01 * before.y and row_drop < MAX_ROOT_ROW_DROP


func root_and_sheet_signal(frame: Image, bare: Image) -> Vector3:
	var root_row := roundi(eye.unproject_position(Vector3.ZERO).y)
	var rows_per_meter := roundi(SIDE / ROOT_VIEW_HEIGHT_M)
	var root_start := root_row - rows_per_meter
	var root_end := root_row + ceili(1.6 * rows_per_meter)
	var sheet_row := root_row - 6 * rows_per_meter
	var totals := Vector3.ZERO
	var previous_row := 0.0
	for y in root_end:
		if y >= sheet_row and y < root_start: continue
		var row_signal := 0.0
		for x in SIDE:
			row_signal += absf(frame.get_pixel(x, y).get_luminance() - bare.get_pixel(x, y).get_luminance())
		if y < sheet_row: totals.y += row_signal
		if y >= root_start and y < root_row: totals.x += row_signal
		if y > root_start: totals.z = maxf(totals.z, previous_row - row_signal)
		previous_row = row_signal
	return totals


func check_overhead() -> bool:
	eye.set_orthogonal(OVERHEAD_VIEW_HEIGHT_M, 0.05, 64.0)
	eye.look_at_from_position(OVERHEAD_FOCUS_M + Vector3.UP * OVERHEAD_HEIGHT_M, OVERHEAD_FOCUS_M, Vector3.FORWARD)
	var full := spray.material_override as ShaderMaterial
	set_surge_environment(full)
	plate.hide()
	spray.hide()
	var bare := await capture()
	spray.show()
	var sheets := await check_overhead_sheets(full, bare)
	return sheets and await check_veil_depth()


func check_overhead_sheets(full: ShaderMaterial, bare: Image) -> bool:
	var passed := true
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		for lane in [SURGE_LEAD_LANE, SURFACE_RETURN_SLOT]:
			set_surge_history([CROWN], [DEEP_HEAD_ON], [lane])
			var frame := await surge_at(SURGE_FORM_AGE_S)
			var coverage := above_shore_signal(frame, bare)
			var share := coverage.y / maxf(coverage.x + coverage.y, 0.001)
			print("Overhead %s lane %d: signal %.2f, seaward %.1f%%" % [material.shader.resource_path,
					lane, coverage.x + coverage.y, share * 100.0])
			save_surge_frame(frame, "overhead-%s-%d" % [material.shader.resource_path.get_file().get_basename(), lane])
			if lane == SURFACE_RETURN_SLOT: passed = passed and coverage.x + coverage.y == 0.0
			else: passed = passed and coverage.y > MIN_OVERHEAD_SIGNAL and share > MIN_SEAWARD_SHARE
	spray.material_override = full
	return passed


func above_shore_signal(frame: Image, bare: Image) -> Vector2:
	var waterline := roundi(eye.unproject_position(Vector3.ZERO).y)
	var coverage := Vector2.ZERO
	for y in SIDE:
		for x in SIDE:
			var contrast := absf(frame.get_pixel(x, y).get_luminance() - bare.get_pixel(x, y).get_luminance())
			if y < waterline: coverage.x += contrast
			else: coverage.y += contrast
	return coverage


func check_veil_depth() -> bool:
	set_surge_history([CROWN], [DEEP_HEAD_ON], [SURGE_VEIL_LANE])
	plate.show()
	move_plate(VEIL_DEPTH_RANGE_M.y)
	spray.hide()
	var bare := await capture()
	var background := bare.get_pixel(SIDE / 2, SIDE / 2).get_luminance()
	spray.show()
	var mist := await surge_at(VEIL_TEST_AGE_S)
	var patch := brightest_patch(mist, background)
	var full := patch_signal(mist, patch, background)
	if full < MIN_VEIL_PATCH_SIGNAL: return false
	var first := await depth_at_fraction(0.20, full, patch, background, VEIL_DEPTH_RANGE_M)
	var last := await depth_at_fraction(0.80, full, patch, background, VEIL_DEPTH_RANGE_M)
	print("Overhead mist depth: signal %.4f z20 %.3f z80 %.3f span %.3f m." % [full, first, last, last - first])
	save_surge_frame(mist, "overhead-veil")
	return last - first > MIN_VEIL_DEPTH_SPAN_M and last < VEIL_DEPTH_RANGE_M.y - MIN_VEIL_DEPTH_SPAN_M


func check_mist_lighting() -> bool:
	var full := spray.material_override as ShaderMaterial
	var target := CROWN_LANDING_POINT + Vector3(0.0, 1.15, 0.8)
	eye.set_orthogonal(MIST_LIGHT_TEST_HEIGHT_M, 0.05, 40.0)
	eye.look_at_from_position(target + Vector3.BACK * 16.0, target)
	plate.hide()
	spray.hide()
	var bare := await capture()
	spray.show()
	sun.visible = true
	sun.light_energy = 0.95
	full.set_shader_parameter("coastal_sky_fill", Vector3(0.28, 0.33, 0.36))
	var passed := true
	for material: ShaderMaterial in [full, half_spray_material(full)]:
		spray.material_override = material
		set_surge_history([CROWN], [DEEP_HEAD_ON], [SURGE_VEIL_LANE])
		material.set_shader_parameter("impact_clock", MIST_LIGHT_TEST_AGE_S)
		passed = await check_mist_light_response(material, bare, target) and passed
	spray.material_override = full
	return passed


func check_mist_light_response(material: ShaderMaterial, bare: Image, target: Vector3) -> bool:
	var right_key := Vector3(1.0, 0.12, 0.10)
	var left_key := Vector3(-right_key.x, right_key.y, right_key.z)
	var back_key := Vector3(0.0, 0.12, -1.0)
	var pass_name := material.shader.resource_path.get_file().get_basename()
	var right_base := mist_moments(await mist_light_frame(material, target, right_key, false), bare)
	var left_base := mist_moments(await mist_light_frame(material, target, left_key, false), bare)
	var right_lit := await mist_light_frame(material, target, right_key, true)
	var left_lit := await mist_light_frame(material, target, left_key, true)
	var right := mist_moments(right_lit, bare)
	var left := mist_moments(left_lit, bare)
	if minf(minf(right.z, left.z), minf(right_base.z, left_base.z)) <= 1.0: return false
	var control := right_base.x / right_base.z - left_base.x / left_base.z
	var lit_shift := right.x / right.z - left.x / left.z
	var back_base := await mist_light_frame(material, target, back_key, false)
	var back_lit := await mist_light_frame(material, target, back_key, true)
	var forward := mist_moments(back_lit, bare).z / maxf(right.z, left.z)
	save_optics_frame(back_base, pass_name + "-mist-backlight-off")
	save_optics_frame(back_lit, pass_name + "-mist-backlight-on")
	save_optics_frame(right_lit, pass_name + "-mist-light-right")
	save_optics_frame(left_lit, pass_name + "-mist-light-left")
	print("Mist lighting %s: control shift %.3f px, side light shift %.3f px, backlight gain %.3fx."
			% [pass_name, control, lit_shift, forward])
	return absf(control) < MIST_CONTROL_SHIFT_PX and lit_shift > MIN_MIST_LIGHT_SHIFT_PX and forward > MIN_MIST_BACKLIGHT_GAIN


func mist_light_frame(material: ShaderMaterial, target: Vector3, key: Vector3, enabled: bool) -> Image:
	sun.look_at_from_position(target + key, target)
	material.set_shader_parameter("spray_mist_light_direction", sun.global_basis.z)
	material.set_shader_parameter(MIST_SCATTER_SHADER_INPUT, enabled)
	return await capture()


func bind_mock_cliff(material: ShaderMaterial, wall_x: float) -> void:
	var span := MOCK_CHART_HALF_M * 2.0
	var slice := Image.create_empty(MOCK_CHART_WIDTH, MOCK_CHART_DEPTH, false, Image.FORMAT_RGB8)
	for z in MOCK_CHART_DEPTH:
		for x in MOCK_CHART_WIDTH:
			var point_x := ((x + 0.5) / MOCK_CHART_WIDTH - 0.5) * span
			var signed_distance := clampf((point_x - wall_x) / MOCK_DISTANCE_BAND_M, -1.0, 1.0)
			slice.set_pixel(x, z, Color(0.5 + 0.5 * signed_distance, 1.0, 0.5))
	var layers: Array[Image] = []
	for layer in MOCK_CHART_LAYERS:
		layers.append(slice)
	var wall := ImageTexture3D.new()
	var installed := wall.create(Image.FORMAT_RGB8, MOCK_CHART_WIDTH, MOCK_CHART_DEPTH, MOCK_CHART_LAYERS, false, layers)
	assert(installed == OK)
	material.set_shader_parameter("rock_waterlines", wall)
	material.set_shader_parameter("rock_chart", Vector4(-MOCK_CHART_HALF_M, -MOCK_CHART_HALF_M, 1.0 / span, 1.0 / span))
	material.set_shader_parameter("rock_slices", Vector2(MOCK_CHART_BASE_M, 1.0 / MOCK_SECTION_STEP_M))


func check_mask(open: Image, rolled: Image, background: float) -> bool:
	var energy := 0.0
	var error := 0.0
	var bright := 0
	var dark := 0
	for y in SIDE:
		for x in SIDE:
			var intensity := open.get_pixel(x, y).get_luminance() - background
			var rotated := rolled.get_pixel(SIDE - 1 - y, x).get_luminance() - background
			energy += maxf(0.0, intensity)
			error += absf(intensity - rotated)
			if intensity > 0.02:
				bright += 1
			if minf(intensity, rotated) < -0.01:
				dark += 1
	var roll_error := error / maxf(energy, 0.0001)
	print("shore mask: bright=%d dark=%d energy=%.3f relative roll error=%.4f" % [bright, dark, energy, roll_error])
	return bright >= 25 and dark <= maxi(2, floori(bright * 0.01)) and roll_error < 0.15


func check_sunlight(patch: Vector2i, lit: float, background: float) -> bool:
	sun.hide()
	var unlit := patch_signal(await capture(), patch, background)
	sun.show()
	var restored := patch_signal(await capture(), patch, background)
	print("Coastal sunlight patch: ambient %.3f, sun %.3f, restored %.3f." % [unlit, lit, restored])
	return lit - unlit > 0.008 and absf(lit - restored) < 0.005


func brightest_patch(image: Image, background: float) -> Vector2i:
	var best := Vector2i.ZERO
	var peak := -INF
	for y in range(0, SIDE - PATCH + 1, PATCH):
		for x in range(0, SIDE - PATCH + 1, PATCH):
			var pos := Vector2i(x, y)
			var value := patch_signal(image, pos, background)
			if value > peak:
				peak = value
				best = pos
	return best


func check_depth(patch: Vector2i, full: float, background: float) -> bool:
	if full <= 0.0:
		return false
	var blocked := (await sample_at(FRONT_PLATE, patch, background)) / full
	var first := await depth_at_fraction(0.20, full, patch, background)
	var last := await depth_at_fraction(0.80, full, patch, background)
	var middle := (await sample_at((first + last) * 0.5, patch, background)) / full
	var span := last - first
	print("Coastal soft contact: patch=%s signal=%.4f blocked=%.3f z20=%.3f z80=%.3f transition=%.3f m midpoint=%.3f" %
			[patch, full, blocked, first, last, span, middle])
	return absf(blocked) < 0.025 and span > MIN_DEPTH_SPAN and span < MAX_DEPTH_SPAN and middle > 0.15 and middle < 0.85

func depth_at_fraction(fraction: float, full: float, patch: Vector2i, background: float,
		depth_range: Vector2 = Vector2(FRONT_PLATE, BACK_PLATE)) -> float:
	var near_m := depth_range.x
	var far_m := depth_range.y
	for step in 9:
		var depth := (near_m + far_m) * 0.5
		if (await sample_at(depth, patch, background)) < full * fraction:
			near_m = depth
		else:
			far_m = depth
	return (near_m + far_m) * 0.5


func patch_signal(image: Image, pos: Vector2i, background: float) -> float:
	var total := 0.0
	for y in range(pos.y, pos.y + PATCH):
		for x in range(pos.x, pos.x + PATCH):
			total += image.get_pixel(x, y).get_luminance() - background
	return total / float(PATCH * PATCH)


func sample_at(depth: float, patch: Vector2i, background: float) -> float:
	move_plate(depth)
	return patch_signal(await capture(), patch, background)


func move_plate(depth: float) -> void:
	plate.global_transform = eye.global_transform.translated_local(Vector3.FORWARD * depth)


func capture() -> Image:
	for frame in 3:
		await RenderingServer.frame_post_draw
	return field.get_texture().get_image()
