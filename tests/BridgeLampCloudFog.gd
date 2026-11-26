extends SceneTree

const SKY := preload("res://world/weather/sky.tscn")
const BRIDGE := preload("res://world/harbour/hydrophone_bridge.tscn")
const SIZE := Vector2i(480, 270)
const SETTLE_FRAMES := 12
const FOG_DENSITY := 0.035
const LAMP_TO_EYE := Vector3(8.0, -2.2, 3.0)
# Open air beside the fixture excludes its emissive glass and metalwork.
const SKY_PATCH := Rect2i(213, 121, 14, 12)
const RIDGE_PATCH := Rect2i(213, 137, 14, 12)
const MIN_LAMP_SIGNAL := 0.01
const SIGNAL_TOLERANCE := 0.04
const MIN_CLOUD_CONTRAST := 0.004
const MAX_RIDGE_CHANGE := 0.001
const MIN_FOG_ATTENUATION := 0.15

var air: WorldEnvironment
var lamp: OmniLight3D
var fog := FogVolume.new()
var camera := Camera3D.new()

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	if RenderingServer.get_current_rendering_method() != "forward_plus":
		push_error("Bridge lamp fog requires Forward+.")
		quit(1)
		return
	root.size = SIZE
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.use_hdr_2d = true
	root.hdr_output_requested = false
	await prepare_sky()
	place_bridge()
	add_distant_ridge()
	quit(0 if await verify_composition() else 1)

func verify_composition() -> bool:
	var clouds := air.compositor
	var lit := await capture(1.0)
	var dark := await capture(0.0)
	air.compositor = Compositor.new()
	var clear_lit := await capture(1.0)
	var clear_dark := await capture(0.0)
	var sky_ok := preserves_scatter(SKY_PATCH, lit, dark, clear_lit, clear_dark)
	var ridge_ok := preserves_scatter(RIDGE_PATCH, lit, dark, clear_lit, clear_dark)
	fog.hide()
	var bare_clear := await capture(0.0)
	air.compositor = clouds
	var bare_cloud := await capture(0.0)
	return verify_background(dark, clear_dark, bare_cloud, bare_clear) and sky_ok and ridge_ok

func prepare_sky() -> void:
	air = SKY.instantiate()
	root.add_child(air)
	air.camera_attributes = null
	var env := air.environment
	env.tonemap_mode = Environment.TONE_MAPPER_LINEAR
	env.adjustment_enabled = false
	env.glow_enabled = false
	env.fog_enabled = false
	env.volumetric_fog_ambient_inject = 0.0
	env.volumetric_fog_length = 32.0
	env.background_energy_multiplier = 0.8
	air.get_node("Sun").light_volumetric_fog_energy = 0.0
	var sky: ShaderMaterial = env.sky.sky_material
	sky.set_shader_parameter(&"squall", 1.0)
	var vapor: Texture2D = sky.get_shader_parameter(&"vapor")
	if vapor.get_image() == null:
		await vapor.changed

func place_bridge() -> void:
	var bridge := BRIDGE.instantiate()
	root.add_child(bridge)
	bridge.set_process(false)
	lamp = bridge.get_node("LanternPivot/LanternLight")
	fog.material = FogMaterial.new()
	fog.material.density = FOG_DENSITY
	fog.size = Vector3.ONE * 12.0
	root.add_child(fog)
	fog.position = lamp.global_position
	root.add_child(camera)
	var eye := lamp.global_position + LAMP_TO_EYE
	camera.look_at_from_position(eye, lamp.global_position, Vector3.UP)

func add_distant_ridge() -> void:
	var ridge := MeshInstance3D.new()
	var face := QuadMesh.new()
	face.size = Vector2(200, 80)
	ridge.mesh = face
	var surface := StandardMaterial3D.new()
	surface.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	surface.albedo_color = Color("#24363f")
	ridge.material_override = surface
	root.add_child(ridge)
	ridge.global_transform = camera.global_transform.translated_local(Vector3(0, -face.size.y / 2, -64))

func capture(fog_energy: float) -> Image:
	lamp.light_volumetric_fog_energy = fog_energy
	for frame in SETTLE_FRAMES:
		await RenderingServer.frame_post_draw
	return root.get_texture().get_image()

func red_delta(patch: Rect2i, first: Image, second: Image) -> float:
	var sum := 0.0
	for y in range(patch.position.y, patch.end.y):
		for x in range(patch.position.x, patch.end.x):
			var point := Vector2i(x, y)
			sum += first.get_pixelv(point).r - second.get_pixelv(point).r
	return sum / patch.get_area()

func preserves_scatter(patch: Rect2i, lit: Image, dark: Image, clear_lit: Image, clear_dark: Image) -> bool:
	var cloudy_signal := red_delta(patch, lit, dark)
	var clear_signal := red_delta(patch, clear_lit, clear_dark)
	print("Bridge lamp at ", patch, " cloudy=", cloudy_signal, " clear=", clear_signal)
	if clear_signal < MIN_LAMP_SIGNAL or absf(cloudy_signal - clear_signal) > SIGNAL_TOLERANCE * clear_signal:
		push_error("Distant clouds must preserve the foreground lamp scatter in linear scene color.")
		return false
	return true

func verify_background(dark: Image, clear_dark: Image, bare_cloud: Image, bare_clear: Image) -> bool:
	var sky_delta := absf(red_delta(SKY_PATCH, dark, clear_dark))
	var bare_delta := absf(red_delta(SKY_PATCH, bare_cloud, bare_clear))
	var ridge_delta := absf(red_delta(RIDGE_PATCH, dark, clear_dark))
	if sky_delta < MIN_CLOUD_CONTRAST or ridge_delta > MAX_RIDGE_CHANGE:
		push_error("The distant ridge must occlude the visible cloud bank. Deltas %s / %s" % [sky_delta, ridge_delta])
		return false
	if sky_delta > bare_delta * (1.0 - MIN_FOG_ATTENUATION):
		push_error("Foreground fog must attenuate distant cloud contrast. Fog %s, bare %s" % [sky_delta, bare_delta])
		return false
	return true
