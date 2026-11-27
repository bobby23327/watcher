extends SceneTree

const SIDE := 144
const PATCH := 4
const AIM := Vector3(0.0, 0.9, 0.3)
const EYE_RANGE := 4.5
const FRONT_PLATE := 1.5
const BACK_PLATE := 7.5
const MIN_DEPTH_SPAN := 0.05
const MAX_DEPTH_SPAN := 0.5
const TEST_ENERGY := 0.83
const TEST_AGE := 0.86
const MIST_LANE := 2
const MIST_VIEW_HEIGHT_M := 6.0
const MIST_WIND_MPS := 6.0
const TEST_WATER_RISE_M := 1.0
const SURGE_LEAD_LANE := 6
const SURGE_APRON_LANE := 8
const SURGE_VEIL_LANE := 9
const SURGE_LANES := [0, SURGE_LEAD_LANE, 7, SURGE_APRON_LANE, SURGE_VEIL_LANE]
const HISTORY_SIDE := 256
const HISTORY_SLOTS := 3
const HISTORY_BANDS := 2
const LANES_PER_SLOT := 10
const SURGE_VIEW_HEIGHT_M := 42.0
const SURGE_INTERVAL_S := 0.10
const SURGE_TAIL_S := 6.7
const SURGE_END_S := 8.4
const SURGE_FORM_AGE_S := 2.4
const SURGE_FALL_AGE_S := 3.7
const ROOT_VIEW_HEIGHT_M := 18.0
const ROOT_WATER_LEVELS_M := [-0.45, -2.6]
const OVERHEAD_HEIGHT_M := 38.0
const OVERHEAD_VIEW_HEIGHT_M := 28.0
const OVERHEAD_FOCUS_M := Vector3(0.0, 0.0, 6.0)
const MIN_OVERHEAD_SIGNAL := 5.0
const MIN_SEAWARD_SHARE := 0.85
const VEIL_TEST_AGE_S := 3.6
const VEIL_DEPTH_RANGE_M := Vector2(27.0, 44.0)
const MIN_VEIL_PATCH_SIGNAL := 0.01
const MIN_VEIL_DEPTH_SPAN_M := 0.8
const MAX_ROOT_ROW_DROP := 0.25
const MAX_CHANGE_PER_SAMPLE := 0.18
const SURGE_CAPTURE_PATH := "res://.godot/shore-volume"
const SURGE_CAPTURE_FLAG := "--capture-surge"
const OPTICS_CAPTURE_PATH := "res://.godot/shore-optics-validation/fixture"
const OPTICS_CAPTURE_FLAG := "--capture-optics"
const FILAMENT_SHADER_INPUT := "use_advected_spray_filaments"
const MIST_SCATTER_SHADER_INPUT := "use_spray_mist_scattering"
const FILAMENT_TEST_ATLAS_FRAME := 7.0
const SPRAY_LAST_ATLAS_FRAME := 15.0
const COLUMN_DURATION_S := Vector2(1.15, 2.6)
const FILAMENT_TEST_CAMERA_M := 2.7
const FILAMENT_CONTROL_LIMIT := 0.006
const MIN_FILAMENT_CONTRAST := 0.04
const MIN_FILAMENT_FLOW_CONTRAST := 0.02
const MIST_LIGHT_TEST_HEIGHT_M := 11.0
const MIST_LIGHT_TEST_AGE_S := 3.15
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
	var extent_m := Vector2.ZERO
	var behind_wall := 0.0
	var in_front_of_wall := 0.0

var field := SubViewport.new()
var eye := Camera3D.new()
var spray := MultiMeshInstance3D.new()
var plate := MeshInstance3D.new()
var sun := DirectionalLight3D.new()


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
	if not await check_column_normals():
		push_error("The water column's baked normals did not respond to sky and grazing light.")
		quit(1)
		return
	if not await check_filament_detail():
		push_error("Near spray lost its filament contrast or no longer follows the baked flow.")
		quit(1)
		return
	if not await check_mist_drift():
		push_error("Coastal mist did not follow the FFT waterline and wind in the rendered view.")
		quit(1)
		return
	if not await check_surge():
		push_error("Storm whitewater failed continuity, shape diversity, terrain contact or root feathering.")
		quit(1)
		return
	if not await check_overhead():
		push_error("Cliff view lost seaward whitewater coverage or mist thickness.")
		quit(1)
		return
	if not await check_mist_lighting():
		push_error("The spray volume did not respond to side and back lighting.")
		quit(1)
		return
	print("Coastal spray passed roll, relighting, mist drift, surge history, fade, shape, terrain, water contact and overhead depth.")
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
	var material := surf.material_override.duplicate() as ShaderMaterial
	var burst := MultiMesh.new()
	burst.transform_format = MultiMesh.TRANSFORM_3D
	burst.use_custom_data = true
	burst.mesh = surf.multimesh.mesh
	burst.instance_count = 1
	burst.set_instance_transform(0, Transform3D.IDENTITY)
	burst.set_instance_custom_data(0, Color(0.0, TEST_ENERGY, 0.0, 0.36))
	material.set_shader_parameter("use_spray_history", false)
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
	if normal == null or normal.get_size() != Vector2(512, 512): return false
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
	var duration := lerpf(COLUMN_DURATION_S.x, COLUMN_DURATION_S.y, TEST_ENERGY)
	material.set_shader_parameter("impact_clock", duration * FILAMENT_TEST_ATLAS_FRAME / SPRAY_LAST_ATLAS_FRAME)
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
	material.set_shader_parameter("fft_sea_field", uniform_sea_height(TEST_WATER_RISE_M))
	material.set_shader_parameter("swell_shelter_domain", Vector4.ZERO)
	material.set_shader_parameter("offshore_rise_m", 0.0)
	material.set_shader_parameter("fft_sea_gains", Vector2.ZERO)
	var calm := mist_moments(await capture(), bare)
	material.set_shader_parameter("fft_sea_gains", Vector2.RIGHT)
	var raised := mist_moments(await capture(), bare)
	material.set_shader_parameter("spray_wind_mps", Vector2.RIGHT * MIST_WIND_MPS)
	var wind := mist_moments(await capture(), bare)
	if minf(calm.z, minf(raised.z, wind.z)) < 1.0: return false
	var rise_m := (calm.y / calm.z - raised.y / raised.z) * MIST_VIEW_HEIGHT_M / SIDE
	var drift_m := (wind.x / wind.z - raised.x / raised.z) * MIST_VIEW_HEIGHT_M / SIDE
	print("Coastal mist vertical lift %.3f m, downwind displacement %.3f m." % [rise_m, drift_m])
	return absf(rise_m - TEST_WATER_RISE_M) < 0.12 and drift_m > 0.45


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
	var feather := await check_surge_root()
	return lifetime and forms and overlap and wall and feather


func set_surge_environment(material: ShaderMaterial) -> void:
	material.set_shader_parameter("use_spray_history", true)
	material.set_shader_parameter("rock_chart", Vector4.ZERO)
	material.set_shader_parameter("coastal_grid", Vector4.ZERO)
	material.set_shader_parameter("u_TideLevel", 0.0)
	material.set_shader_parameter("offshore_rise_m", 0.0)
	material.set_shader_parameter("fft_sea_gains", Vector2.ZERO)
	material.set_shader_parameter("particle_wave_gain", 0.0)
	material.set_shader_parameter("cross_sea_primary", Vector4.ZERO)
	material.set_shader_parameter("special_sea_state", Vector3.ZERO)
	material.set_shader_parameter("spray_wind_mps", Vector2.ZERO)
	material.set_shader_parameter("spray_activity", 1.0)


func set_surge_history(contacts: Array[Color], shores: Array[Color], lanes: Array = SURGE_LANES) -> void:
	var history := Image.create_empty(HISTORY_SIDE, HISTORY_SIDE * HISTORY_SLOTS * HISTORY_BANDS, false, Image.FORMAT_RGBAF)
	var pixel := HISTORY_SIDE / 2
	var slot_stride := HISTORY_SIDE * HISTORY_BANDS
	spray.multimesh.instance_count = contacts.size() * lanes.size()
	for slot in contacts.size():
		var row := pixel + slot * slot_stride
		history.set_pixel(pixel, row, contacts[slot])
		history.set_pixel(pixel, row + HISTORY_SIDE, shores[slot])
		for lane_index in lanes.size():
			var instance := slot * lanes.size() + lane_index
			spray.multimesh.set_instance_transform(instance, Transform3D.IDENTITY)
			var lane: int = lanes[lane_index]
			spray.multimesh.set_instance_custom_data(instance, Color(0.0, 0.0, slot * LANES_PER_SLOT + lane, 0.0))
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
	var low := Vector2i(SIDE, SIDE)
	var high := -Vector2i.ONE
	for y in SIDE:
		for x in SIDE:
			var contrast := absf(frame.get_pixel(x, y).get_luminance() - bare.get_pixel(x, y).get_luminance())
			result.mass += contrast
			result.x_moment += contrast * (x + 0.5)
			if wall_pixel >= 0:
				if x + 2 < wall_pixel: result.behind_wall += contrast
				if x > wall_pixel + 3: result.in_front_of_wall += contrast
			if contrast > SURGE_SIGNAL:
				low = low.min(Vector2i(x, y))
				high = high.max(Vector2i(x, y))
	result.extent_m = Vector2((high - low + Vector2i.ONE).max(Vector2i.ZERO)) * SURGE_VIEW_HEIGHT_M / SIDE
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
	var runout_frame := await surge_at(SURGE_FORM_AGE_S)
	var runout := measure_surge(runout_frame, bare)
	save_surge_frame(runout_frame, "shallow-runout")
	var shift := absf(crown.x_moment / maxf(crown.mass, 0.001) - slant.x_moment / maxf(slant.mass, 0.001))
	print("Crown %s, glancing sheet %s, shallow runout %s, glancing centroid shift %.2f px."
			% [crown.extent_m, slant.extent_m, runout.extent_m, shift])
	return crown.extent_m.x >= 12.0 and crown.extent_m.y >= 13.0 \
			and slant.extent_m.y > 5.0 and shift > 0.06 * SIDE and runout.mass > 3.0 \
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
		var frame := await surge_at(SURGE_FALL_AGE_S)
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
		for lane in [SURGE_LEAD_LANE, SURGE_APRON_LANE]:
			set_surge_history([CROWN], [DEEP_HEAD_ON], [lane])
			var frame := await surge_at(SURGE_FORM_AGE_S)
			var coverage := above_shore_signal(frame, bare)
			var share := coverage.y / maxf(coverage.x + coverage.y, 0.001)
			print("Overhead %s lane %d: signal %.2f, seaward %.1f%%" % [material.shader.resource_path,
					lane, coverage.x + coverage.y, share * 100.0])
			save_surge_frame(frame, "overhead-%s-%d" % [material.shader.resource_path.get_file().get_basename(), lane])
			passed = passed and coverage.y > MIN_OVERHEAD_SIGNAL and share > MIN_SEAWARD_SHARE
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
	var target := Vector3(0.0, 3.2, 2.5)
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
