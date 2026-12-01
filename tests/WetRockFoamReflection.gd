extends SceneTree

const BASALT := preload("res://world/island/materials/basalt.gdshader")
const ORIGIN := Vector3(0.5, 1.12, 0.5)
const FIELD_SIDE := 256
const QUAD_SIZE := 0.28
const OUTPUT := "res://.godot/wet-rock-foam"
var view := SubViewport.new()
var eye := Camera3D.new()
var rock := MeshInstance3D.new()
var material := ShaderMaterial.new()
var results := {}

func _initialize() -> void:
	call_deferred("run")

func run() -> void:
	if RenderingServer.get_rendering_device() == null or DirAccess.make_dir_recursive_absolute(OUTPUT) != OK:
		push_error("Wet-rock highlights require a graphics device and a writable output directory.")
		quit(1)
		return
	setup()
	await observe("receded_foam")
	material.set_shader_parameter("foam_history", foam_strip())
	await observe("lit_foam")
	material.set_shader_parameter("sea_scatter_irradiance", Vector4.ZERO)
	await observe("sky_only")
	material.set_shader_parameter("sea_sky_fill", Vector3.ZERO)
	await observe("night")
	light_foam()
	await check_geometry()
	print("Wet rock RGB luminance ", results)
	var peak: float = results.lit_foam
	var passed: bool = peak > results.receded_foam + 0.006 and peak > results.sky_only + 0.003
	passed = passed and results.sky_only > results.night + 0.003
	for gate in ["dry_rock", "landward", "ridge", "raised_wave", "field_edge", "upward_ray"]:
		passed = passed and results[gate] < peak - 0.004
	if not passed: push_error("A wet-rock reflection failed its illumination, waterline or visibility control.")
	view.queue_free()
	await view.tree_exited
	quit(0 if passed else 1)

func setup() -> void:
	view.size = Vector2i(96, 96)
	view.own_world_3d = true
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(view)
	eye.environment = Environment.new()
	eye.environment.background_mode = Environment.BG_SKY
	eye.environment.sky = Sky.new()
	var sky := PanoramaSkyMaterial.new()
	var dark := Image.create_empty(8, 4, false, Image.FORMAT_RGB8)
	dark.fill(Color(0.025, 0.03, 0.04))
	sky.panorama = ImageTexture.create_from_image(dark)
	eye.environment.sky.sky_material = sky
	eye.environment.reflected_light_source = Environment.REFLECTION_SOURCE_SKY
	eye.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	eye.environment.ambient_light_color = Color(0.02, 0.02, 0.02)
	eye.projection = Camera3D.PROJECTION_ORTHOGONAL
	eye.size = QUAD_SIZE * 1.12
	view.add_child(eye)
	eye.make_current()
	var quad := QuadMesh.new()
	quad.size = Vector2.ONE * QUAD_SIZE
	rock.mesh = quad
	material.shader = BASALT
	rock.material_override = material
	view.add_child(rock)
	rock.rotation.y = PI / 2
	pose(ORIGIN, 2.0)
	setup_fields()

func pose(origin: Vector3, eye_height: float) -> void:
	rock.position = origin
	eye.look_at_from_position(origin + Vector3(4, eye_height, 0), origin)

func setup_fields() -> void:
	material.set_shader_parameter("wet_coast_from_world", Transform3D.IDENTITY)
	material.set_shader_parameter("coastal_wet_enabled", true)
	material.set_shader_parameter("coastal_wet_clock", 2.0)
	material.set_shader_parameter("foam_history_blend", 1.0)
	material.set_shader_parameter("wind_sea_detail", load("res://world/weather/wind_sea_detail.res"))
	material.set_shader_parameter("fft_snapshot_timing", Vector2(0.5, 2))
	material.set_shader_parameter("fft_sea_gains", Vector2.RIGHT)
	material.set_shader_parameter("fft_sea_field", atlas(0.0))
	material.set_shader_parameter("coastal_bed", terrain(false))
	impact_at(ORIGIN, Vector2.RIGHT)
	light_foam()

func light_foam() -> void:
	material.set_shader_parameter("solar_direction", Vector3.UP)
	material.set_shader_parameter("sea_sky_fill", Vector3(0.35, 0.38, 0.40))
	material.set_shader_parameter("sea_scatter_irradiance", Vector4(2.0, 1.9, 1.8, 0.0))

func check_geometry() -> void:
	material.set_shader_parameter("coastal_wet_enabled", false)
	await observe("dry_rock")
	material.set_shader_parameter("coastal_wet_enabled", true)
	impact_at(ORIGIN, Vector2.LEFT)
	await observe("landward")
	impact_at(ORIGIN, Vector2.RIGHT)
	material.set_shader_parameter("coastal_bed", terrain(true))
	await observe("ridge")
	material.set_shader_parameter("coastal_bed", terrain(false))
	material.set_shader_parameter("fft_sea_field", atlas(0.84))
	await observe("raised_wave")
	material.set_shader_parameter("fft_sea_field", atlas(0))
	pose(ORIGIN, -0.7)
	await observe("upward_ray")
	var boundary := Vector3(127.5, ORIGIN.y, ORIGIN.z)
	var edge_history := Image.create_empty(FIELD_SIDE, FIELD_SIDE, false, Image.FORMAT_RGBAF)
	edge_history.fill(Color.WHITE)
	material.set_shader_parameter("foam_history", ImageTexture.create_from_image(edge_history))
	pose(boundary, 2)
	impact_at(boundary, Vector2.RIGHT)
	await observe("field_edge")

func impact_at(origin: Vector3, outward: Vector2) -> void:
	var center := Vector2i(Vector2(origin.x, origin.z).floor()) + Vector2i.ONE * (FIELD_SIDE / 2)
	var events := Image.create_empty(FIELD_SIDE, FIELD_SIDE, false, Image.FORMAT_RGBAF)
	events.set_pixelv(center, Color(0, 0, 1, 1))
	var marks := Image.create_empty(FIELD_SIDE, FIELD_SIDE + 1, false, Image.FORMAT_RGBAF)
	marks.set_pixelv(center, Color(0, 0, 1, 6.25))
	marks.set_pixel(0, FIELD_SIDE, Color(0, 0, 1, 1))
	var lookup := Image.create_empty(FIELD_SIDE, FIELD_SIDE, false, Image.FORMAT_RGBA8)
	lookup.set_pixelv(center, Color(128.0/255, 128.0/255, 0.5 + 0.5 * outward.x, 0.5 + 0.5 * outward.y))
	material.set_shader_parameter("coastal_impacts", ImageTexture.create_from_image(events))
	material.set_shader_parameter("coastal_wet_history", ImageTexture.create_from_image(marks))
	material.set_shader_parameter("coastal_footprints", ImageTexture.create_from_image(lookup))

func foam_strip() -> Texture2D:
	var image := Image.create_empty(FIELD_SIDE, FIELD_SIDE, false, Image.FORMAT_RGBAF)
	image.fill_rect(Rect2i(130, 122, 3, 14), Color(0.9, 0.1, 0.95))
	return ImageTexture.create_from_image(image)

func atlas(height: float) -> Texture2D:
	var image := Image.create_empty(64, 780, false, Image.FORMAT_RGBH)
	for row in [0, 390]: image.fill_rect(Rect2i(0, row, 64, 65), Color(0, height, 0))
	return ImageTexture.create_from_image(image)

func terrain(blocked: bool) -> Texture2D:
	var image := Image.create_empty(320, 320, false, Image.FORMAT_RGBAF)
	image.fill(Color(0.16, 0, 0, -6))
	if blocked: image.fill_rect(Rect2i(161, 151, 1, 20), Color(0, 1, 0, 6))
	return ImageTexture.create_from_image(image)

func observe(label: String) -> void:
	for i in 3: await RenderingServer.frame_post_draw
	var image := view.get_texture().get_image()
	var mean := 0.0
	for y in range(40, 56):
		for x in range(40, 56): mean += image.get_pixel(x, y).get_luminance() / 256.0
	results[label] = mean
	if image.save_png(OUTPUT + "/" + label + ".png") != OK:
		push_error("Cannot save the wet-rock reflection evidence.")
		quit(1)
