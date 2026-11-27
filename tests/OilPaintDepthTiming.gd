extends "res://tests/OilPaintComparison.gd"

const FIXED_FOUR := "fixed_4"
const FIXED_FIVE := "fixed_5"
const DEPTH_BRUSH := "depth_2_to_5"
const SAMPLE_ORDER := [FIXED_FOUR, FIXED_FIVE, DEPTH_BRUSH, DEPTH_BRUSH, FIXED_FIVE, FIXED_FOUR]

func run() -> void:
	if not configure(): return
	_eye = Camera3D.new()
	_eye.fov = 55.0
	root.add_child(_eye)
	_eye.make_current()
	_centre = _eye.global_transform
	var environment := Environment.new()
	environment.background_mode = Environment.BG_COLOR
	environment.background_color = Color(0.12, 0.16, 0.2)
	_eye.environment = environment
	_eye.compositor = Compositor.new()
	_eye.compositor.compositor_effects = [PAINT.new()]
	if not attach_timing_markers(): return
	_profile.ApplyPreset(Preset.PROJECT_DEFAULT)
	var fixed := make_fixed_profile()
	if fixed == null: return
	make_fixture()
	var extent: Vector2i = EXTENTS[1]
	root.size = extent
	if not await measure_profiles("far", extent, fixed): return
	add_near_cards(extent)
	if not await measure_profiles("mixed", extent, fixed): return
	_eye.compositor = null
	_paint.ReleaseOnRenderThread()
	await RenderingServer.frame_post_draw
	quit()

func make_fixed_profile() -> RefCounted:
	var path := _directory.path_join("fixed-profile.cfg")
	var config := ConfigFile.new()
	if _profile.SaveTo(path) != OK or config.load(path) != OK or not config.has_section_key("filter", "depth_brush"):
		fail("Cannot capture the project depth brush settings.")
		return null
	config.erase_section_key("filter", "depth_brush")
	var fixed := PROFILE.new()
	if config.save(path) != OK or fixed.LoadFrom(path) != OK:
		fail("Cannot load the fixed-radius control.")
		return null
	return fixed

func measure_profiles(scene: String, extent: Vector2i, fixed: RefCounted) -> bool:
	for index in SAMPLE_ORDER.size():
		var mode: String = SAMPLE_ORDER[index]
		if mode == DEPTH_BRUSH:
			_paint.Apply(_profile, 0.0)
		else:
			if fixed.SetAmount("radius", 4.0 if mode == FIXED_FOUR else 5.0) != OK:
				return fail("Cannot select the fixed comparison radius.")
			_paint.Apply(fixed, 0.0)
		set_pan(0.5)
		await settle()
		if root.get_texture().get_size() != Vector2(extent): return fail("The target is not native 1080p.")
		if not await measure("%s-%02d-%s" % [scene, index + 1, mode], extent): return false
	return true

func add_near_cards(extent: Vector2i) -> void:
	var shader := Shader.new()
	shader.code = """shader_type spatial;
		render_mode unshaded, fog_disabled;
		void fragment() {
			vec2 cell = floor(UV * vec2(116.0, 79.0));
			ALBEDO = mix(vec3(0.09, 0.18, 0.27), vec3(0.55, 0.32, 0.21), mod(cell.x + cell.y, 2.0));
		}"""
	var material := ShaderMaterial.new()
	material.shader = shader
	place_card(Rect2(0.05, 0.13, 0.42, 0.78), 1.75, extent, material)
	place_card(Rect2(0.49, 0.17, 0.42, 0.72), 6.5, extent, material)

func place_card(rect: Rect2, depth: float, extent: Vector2i, material: Material) -> void:
	var center := _eye.project_position(rect.get_center() * Vector2(extent), depth)
	var corner := _eye.project_position(rect.position * Vector2(extent), depth)
	var span := Vector2(absf(center.x - corner.x), absf(center.y - corner.y)) * 2.0
	card(center, span, material)
