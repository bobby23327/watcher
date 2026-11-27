extends SceneTree

const BASE := "res://world/weather/shore_impact/"
const SIDE := 256
const DROPS := 36
const BIRTH := 10.0
const HIT_AGE := 0.64
var field := SubViewport.new()
var motion := ShaderMaterial.new()


func _initialize() -> void:
	run.call_deferred()


func run() -> void:
	set_up_view()
	set_up_impact()
	set_up_particles()
	var empty := await at_time(BIRTH)
	var young := await at_time(BIRTH + HIT_AGE)
	var held := await at_time(BIRTH + HIT_AGE)
	var older := await at_time(BIRTH + HIT_AGE + 0.30)
	motion.set_shader_parameter("regional_wind", Vector2(6.0, 0.0))
	var wind := await at_time(BIRTH + HIT_AGE)
	var rewind := await at_time(BIRTH)
	print("Impact droplet pixels: birth %d, burst %d, later %d, wind %d." % [empty.x, young.x, older.x, wind.x])
	var stable := young == held and empty == rewind
	var transported := wind.x > 0 and wind.y > young.y + 4.0
	if empty.x != 0 or young.x < 20 or older.x < 5 or young == older or not stable or not transported:
		push_error("Coastal fine spray failed strike, motion, hold, wind, or rewind checks.")
		quit(1)
		return
	quit()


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


func set_up_impact() -> void:
	var history := Image.create_empty(SIDE, SIDE * 12, false, Image.FORMAT_RGBAF)
	history.set_pixel(128, 128, Color(BIRTH, 0.0, 1.0, 4.5))
	motion.set_shader_parameter("coastal_spray_history", ImageTexture.create_from_image(history))
	var selected := Image.create_empty(256, 2, false, Image.FORMAT_RGBAF)
	selected.set_pixel(144, 0, Color(0.0, 0.0, 1.0, BIRTH))
	selected.set_pixel(144, 1, Color(0.0, 1.0, 1.0, 1.0))
	motion.set_shader_parameter("crest_selection", ImageTexture.create_from_image(selected))


func set_up_particles() -> void:
	var drops := GPUParticles3D.new()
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


func at_time(clock: float) -> Vector2:
	motion.set_shader_parameter("impact_clock", clock)
	for frame in 5:
		await RenderingServer.frame_post_draw
	var image := field.get_texture().get_image()
	var count := 0
	var sum_x := 0.0
	for y in image.get_height():
		for x in image.get_width():
			if image.get_pixel(x, y).get_luminance() < 0.04: continue
			count += 1
			sum_x += x
	return Vector2(count, sum_x / maxf(1.0, count))