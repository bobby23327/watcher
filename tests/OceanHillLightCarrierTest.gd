extends SceneTree

const PROBE := preload("res://tests/ocean_hill_light_carrier.gdshader")
const MAX_GAIN_DIFFERENCE := 0.002
const SIZE := Vector2i(3, 3)
var _field := SubViewport.new()
var _material := ShaderMaterial.new()

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	if not RenderingServer.get_rendering_device() or PROBE.get_shader_uniform_list().is_empty():
		push_error("Ocean hill illumination requires a compiled Forward+ shader.")
		quit(1)
		return
	_build_probe()
	var shade := await _capture(0.0, Vector2.ONE)
	var sunlight := await _capture(0.63, Vector2.ONE)
	var minimum_gain := INF
	var maximum_gain := -INF
	var maximum_error := 0.0
	for carriers in [Vector2(0.25, 0.125), Vector2(1.0 / 1024, 1.0), Vector2(0.25, 1.0 / 16)]:
		var sample := await _capture(0.63, carriers)
		var metrics := _measure(sunlight, sample)
		minimum_gain = minf(minimum_gain, metrics.x)
		maximum_gain = maxf(maximum_gain, metrics.y)
		maximum_error = maxf(maximum_error, metrics.z)
	var windward := sunlight.get_pixel(0, 0).r - sunlight.get_pixel(0, 1).r
	var valley := sunlight.get_pixel(0, 2).r / sunlight.get_pixel(0, 0).r
	var green := sunlight.get_pixel(1, 0).g - shade.get_pixel(1, 0).g
	var unlit := maxf(absf(sunlight.get_pixel(2, 0).g - 1.0), absf(sunlight.get_pixel(1, 2).g - 1.0))
	_field.free()
	print("Hill light carrier gain [%.4f, %.4f], peak difference %.6f, opposing faces %.4f, valley ratio %.4f, crest transmission %.4f." % [
		minimum_gain, maximum_gain, maximum_error, windward, valley, green])
	if minimum_gain <= 0.0 or maximum_error > MAX_GAIN_DIFFERENCE or windward < 0.05 or valley > 0.65 or green < 0.4 or unlit > MAX_GAIN_DIFFERENCE:
		push_error("The same local light must preserve hill pigment and crest transmission as station light carriers change.")
		quit(1)
		return
	quit()

func _build_probe() -> void:
	_field.size = SIZE
	_field.disable_3d = true
	_field.use_hdr_2d = true
	_field.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	_material.shader = PROBE
	_material.set_shader_parameter("sea_scatter_to_sun", Vector3(0.8, 0.6, 0))
	_material.set_shader_parameter("sea_cloud_active", 1.0)
	# The station carrier can be dark while the offshore receiver lies ahead of the cloud wall.
	_material.set_shader_parameter("cloud_wall_front", Vector4(1, 0, -100, 1))
	var card := ColorRect.new()
	card.material = _material
	card.size = SIZE
	_field.add_child(card)
	root.add_child(_field)

func _capture(transmission: float, carriers: Vector2) -> Image:
	var cloud := Image.create(1, 1, false, Image.FORMAT_RF)
	cloud.fill(Color(transmission, 0, 0, 1))
	_material.set_shader_parameter("sea_cloud_later", ImageTexture.create_from_image(cloud))
	_material.set_shader_parameter("island_solar_gain", carriers.x)
	_material.set_shader_parameter("cloud_wall_light_carriers", Vector3(carriers.y, 1, 1))
	for i in 3:
		await RenderingServer.frame_post_draw
	return _field.get_texture().get_image()

func _measure(reference: Image, sample: Image) -> Vector3:
	var metrics := Vector3(INF, -INF, 0.0)
	for y in SIZE.y:
		for x in SIZE.x:
			var a := reference.get_pixel(x, y)
			var b := sample.get_pixel(x, y)
			var rgb := Vector3(b.r, b.g, b.b)
			if not rgb.is_finite() or b.a < 0.99:
				return Vector3(-INF, INF, INF)
			var error := (rgb - Vector3(a.r, a.g, a.b)).abs()
			metrics.x = minf(metrics.x, rgb[rgb.min_axis_index()])
			metrics.y = maxf(metrics.y, rgb[rgb.max_axis_index()])
			metrics.z = maxf(metrics.z, error[error.max_axis_index()])
	return metrics
