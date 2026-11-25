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
	print("Frozen coastal spray passed world-space roll, directional relighting and soft contact in both views.")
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
	material.set_shader_parameter("fixed_coastal_cells", false)
	material.set_shader_parameter("has_coastal_wind", false)
	material.set_shader_parameter("coastal_wind_field", null)
	material.set_shader_parameter("coastal_events", null)
	material.set_shader_parameter("impact_clock", TEST_AGE)
	material.set_shader_parameter("spray_wind_mps", Vector2.ZERO)
	material.set_shader_parameter("coast_from_world", Transform3D.IDENTITY)
	material.set_shader_parameter("coastal_sky_fill", Vector3(0.73, 0.81, 0.86))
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

func depth_at_fraction(fraction: float, full: float, patch: Vector2i, background: float) -> float:
	var near_m := FRONT_PLATE
	var far_m := BACK_PLATE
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
