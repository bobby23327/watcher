extends SceneTree

const BASE := "res://world/weather/shore_impact/"
const SIDE := 256
const DROPS := 36
const BIRTH := 10.0
const HIT_AGE := 0.64
var field := SubViewport.new()
var motion := ShaderMaterial.new()
var drops := GPUParticles3D.new()


func _initialize() -> void:
	run.call_deferred()


func run() -> void:
	set_up_view()
	set_up_impact(1.0, 4.5)
	set_up_particles()
	for probe: Callable in [check_ballistics, check_wave_strength, check_breakup]:
		if not await probe.call():
			push_error("Shore droplet regression failed in %s." % probe.get_method())
			quit(1)
			return
	quit()


func check_ballistics() -> bool:
	var empty := await at_time(BIRTH)
	var young := await at_time(BIRTH + HIT_AGE, "strong")
	var held := await at_time(BIRTH + HIT_AGE)
	var older := await at_time(BIRTH + HIT_AGE + 0.30)
	motion.set_shader_parameter("regional_wind", Vector2(6.0, 0.0))
	var wind := await at_time(BIRTH + HIT_AGE)
	var rewind := await at_time(BIRTH)
	motion.set_shader_parameter("regional_wind", Vector2.ZERO)
	print("Impact droplet pixels: birth %d, burst %d, later %d, wind %d." % [empty.x, young.x, older.x, wind.x])
	return young == held and empty == rewind and empty.x == 0 and young.x >= 20 and older.x >= 5 \
			and young != older and wind.x > 0 and wind.y > young.y + 4.0


func check_wave_strength() -> bool:
	const EARLY_S := 0.37
	var strong := await at_time(BIRTH + EARLY_S, "strong-early")
	set_up_impact(0.33, 0.68)
	var weak := await at_time(BIRTH + EARLY_S, "weak")
	var spent := await at_time(BIRTH + HIT_AGE + 0.30)
	print("Fine spray at %.2fs: mild hit %d px, strong hit %d px, top rises %.1f px, mild tail %d px." % [
			EARLY_S, weak.x, strong.x, weak.z - strong.z, spent.x])
	return weak.x >= 2 and strong.x > 2.0 * weak.x and weak.z > strong.z + 20.0 and spent.x == 0


func check_breakup() -> bool:
	drops.hide()
	var eye := field.get_camera_3d()
	eye.set_orthogonal(0.25, 0.05, 1.0)
	eye.look_at_from_position(Vector3.BACK * 0.45, Vector3.ZERO)
	var ribbon := MultiMesh.new()
	ribbon.transform_format = MultiMesh.TRANSFORM_3D
	ribbon.use_colors = true
	ribbon.use_custom_data = true
	ribbon.mesh = drops.draw_pass_1
	ribbon.instance_count = 1
	ribbon.set_instance_transform(0, Transform3D.IDENTITY)
	ribbon.set_instance_custom_data(0, Color(0.0, 2.0, 0.0, 0.027))
	var strand := MultiMeshInstance3D.new()
	strand.multimesh = ribbon
	field.add_child(strand)
	var intact := await sample_ribbon(ribbon, 0.0, "intact")
	var split := await sample_ribbon(ribbon, 1.0, "split")
	print("Liquid ligament occupied vertical bands: fresh %d, pinched %d." % [intact, split])
	return intact == 1 and split == 2


func sample_ribbon(ribbon: MultiMesh, breakup: float, label: String) -> int:
	ribbon.set_instance_color(0, Color(0.6, breakup, 0.5, 1.0))
	var image := await capture_frame(label)
	var bands := 0
	var previous := false
	for y in image.get_height():
		var filled := image.get_pixel(image.get_width() / 2, y).get_luminance() > 0.04
		if filled and not previous: bands += 1
		previous = filled
	return bands


func set_up_view() -> void:
	field.size = Vector2i(512, 320)
	field.world_3d = World3D.new()
	field.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(field)
	var eye := Camera3D.new()
	eye.environment = Environment.new()
	eye.environment.background_mode = Environment.BG_COLOR
	eye.environment.background_color = Color.BLACK
	eye.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	eye.environment.ambient_light_color = Color.WHITE
	eye.environment.ambient_light_energy = 1.0
	field.add_child(eye)
	eye.set_orthogonal(7.0, 0.05, 40.0)
	eye.look_at_from_position(Vector3(0, 3, 9), Vector3(0, 3, 0))
	eye.make_current()
	motion.shader = load(BASE + "impact_droplets_process.gdshader")
	motion.set_shader_parameter("coastal_eye", eye.position)
	motion.set_shader_parameter("spray_activity", 1.0)


func set_up_impact(energy: float, drive_m: float) -> void:
	var history := Image.create_empty(SIDE, SIDE * 12, false, Image.FORMAT_RGBAF)
	history.set_pixel(128, 128, Color(BIRTH, 0.0, energy, drive_m))
	motion.set_shader_parameter("coastal_spray_history", ImageTexture.create_from_image(history))
	var selected := Image.create_empty(256, 2, false, Image.FORMAT_RGBAF)
	selected.set_pixel(144, 0, Color(0.0, 0.0, 1.0, BIRTH))
	selected.set_pixel(144, 1, Color(0.0, 1.0, 1.0, 1.0))
	motion.set_shader_parameter("crest_selection", ImageTexture.create_from_image(selected))


func set_up_particles() -> void:
	var beads := ShaderMaterial.new()
	beads.shader = load(BASE + "impact_droplets.gdshader")
	motion.set_shader_parameter("drops_per_crest", DROPS)
	drops.amount = 100 * DROPS
	drops.fixed_fps = 0
	drops.explosiveness = 1.0
	drops.interpolate = false
	drops.local_coords = true
	drops.process_material = motion
	drops.draw_pass_1 = QuadMesh.new()
	drops.draw_pass_1.material = beads
	drops.visibility_aabb = AABB(Vector3.ONE * -10.0, Vector3.ONE * 20.0)
	field.add_child(drops)
	drops.emitting = true


func at_time(clock: float, label: String = "") -> Vector3:
	motion.set_shader_parameter("impact_clock", clock)
	var image := await capture_frame(label)
	var highest := image.get_height()
	var count := 0
	var sum_x := 0.0
	for y in image.get_height():
		for x in image.get_width():
			if image.get_pixel(x, y).get_luminance() < 0.04: continue
			highest = mini(highest, y)
			count += 1
			sum_x += x
	return Vector3(count, sum_x / maxf(1.0, count), highest)


func capture_frame(label: String) -> Image:
	for frame in 5:
		await RenderingServer.frame_post_draw
	var image := field.get_texture().get_image()
	if not label.is_empty() and OS.get_cmdline_user_args().has("--capture-droplets"):
		assert(image.save_png("res://.godot/shore-drops-" + label + ".png") == OK)
	return image
