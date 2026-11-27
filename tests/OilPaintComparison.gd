extends SceneTree

enum Preset { EVERYDAY, BRISTLE, KNIFE, LANDSCAPE }
enum SeaState { BLUE_HOUR, SQUALL, DEAD_CALM }
enum CaptureMode { TIMING, IMAGES, STILLS }

class TimingMarker extends CompositorEffect:
	var label: String

	func _init(tag: String) -> void:
		label = tag
		effect_callback_type = EFFECT_CALLBACK_TYPE_POST_TRANSPARENT

	func _render_callback(_stage: int, _data: RenderData) -> void:
		RenderingServer.get_rendering_device().capture_timestamp(label)

const SURVEY := preload("res://survey/island_survey.tscn")
const PROFILE := preload("res://world/materials/oil_paint/OilPaintProfile.cs")
const PAINT := preload("res://world/materials/oil_paint/OilPaintEffect.cs")
const CAPTURE := preload("res://tests/SdrReferenceCapture.cs")
const DEFAULT_OUTPUT := "res://.godot/oil-paint-first-pass"
const EXTENTS := [Vector2i(1280, 720), Vector2i(1920, 1080), Vector2i(3840, 2160)]
const PRESETS := {"everyday": Preset.EVERYDAY, "landscape": Preset.LANDSCAPE}
const FROZEN_HOUR := 15.0
const SETTLE_FRAMES := 18
const PAN_SPAN_DEGREES := 2.4
const PAN_CAPTURE_FRAMES := 48
const NS_PER_MS := 1000000.0
const US_PER_MS := 1000.0
const MS_PER_SECOND := 1000.0
const BEGIN := "oil_paint_compare.begin"
const END := "oil_paint_compare.end"

var _capture := CAPTURE.new()
var _profile := PROFILE.new()
var _paint: CompositorEffect
var _eye: Camera3D
var _centre: Transform3D
var _directory: String
var _sample_count: int
var _capture_mode: CaptureMode
var _fixture_preset := "landscape"
var _view_begin: String
var _view_end: String
var _timestamps: Dictionary
var _timing_mutex := Mutex.new()

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	if not configure(): return
	var survey := await start_survey()
	if survey == null: return
	for extent: Vector2i in EXTENTS:
		if not await measure_extent(extent): return
	if _capture_mode == CaptureMode.IMAGES and not await capture_pan(): return
	survey.queue_free()
	await process_frame
	if _capture_mode != CaptureMode.TIMING and not await capture_fixture(): return
	quit()

func configure() -> bool:
	return configure_args(OS.get_cmdline_user_args())

func configure_args(args: PackedStringArray) -> bool:
	var modes := {"timing": CaptureMode.TIMING, "images": CaptureMode.IMAGES, "stills": CaptureMode.STILLS}
	if args.size() < 3 or args.size() > 5 or not args[1].is_valid_int() or not modes.has(args[2]):
		return fail("Use -- label frame_count timing|images|stills [fixture_preset] [output_directory].")
	if not args[0].is_valid_identifier(): return fail("The output label must be an identifier.")
	_sample_count = int(args[1])
	if _sample_count < 32: return fail("At least 32 measured draws are required.")
	_fixture_preset = args[3] if args.size() >= 4 else _fixture_preset
	if not PRESETS.has(_fixture_preset): return fail("Unknown fixture preset " + _fixture_preset)
	_directory = (args[4] if args.size() == 5 else DEFAULT_OUTPUT).path_join(args[0])
	if DirAccess.make_dir_recursive_absolute(_directory) != OK: return fail("Cannot create " + _directory)
	_capture_mode = modes[args[2]]
	return configure_viewport()

func configure_viewport() -> bool:
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.borderless = true
	root.size = EXTENTS[0]
	root.scaling_3d_scale = 1.0
	root.msaa_3d = Viewport.MSAA_2X
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	var rid := root.get_viewport_rid()
	_view_begin = "vp_begin_" + str(rid.get_id())
	_view_end = "vp_end_" + str(rid.get_id())
	RenderingServer.viewport_set_measure_render_time(rid, true)
	return true

func start_survey() -> Node3D:
	seed(40352)
	var survey := SURVEY.instantiate()
	root.add_child(survey)
	if survey.Station.SetWeather(SeaState.BLUE_HOUR) != OK or survey.Station.Clock.SetHour(FROZEN_HOUR) != OK:
		fail("Cannot set the frozen coastal weather and time.")
		return null
	if survey.Station.Clock.SetRateMultiplier(0.0) != OK:
		fail("Cannot freeze the coastal environment.")
		return null
	survey.Display.hide()
	var survey_rig: Node3D = survey.Rig
	var stop := survey.get_node("SurveyModule/Viewpoints/Headland")
	survey_rig.Frame(stop)
	survey_rig.set_process(false)
	_eye = survey_rig.Camera
	_eye.physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF
	_centre = _eye.global_transform
	return survey if attach_timing_markers() else null

func attach_timing_markers() -> bool:
	var effects := _eye.compositor.compositor_effects.duplicate()
	for index in effects.size():
		if effects[index].get_script() != PAINT: continue
		_paint = effects[index]
		effects.insert(index, TimingMarker.new(BEGIN))
		effects.insert(index + 2, TimingMarker.new(END))
		_eye.compositor = Compositor.new()
		_eye.compositor.compositor_effects = effects
		return true
	return fail("The production oil paint effect is missing from the active camera.")

func measure_extent(extent: Vector2i) -> bool:
	root.size = extent
	var prefix := str(extent.y)
	for preset: String in PRESETS:
		set_preset(preset)
		set_pan(0.5)
		await settle()
		if root.get_texture().get_size() != Vector2(extent): return fail("The target is not native " + prefix)
		var label := prefix + "-" + preset
		if not await measure(label, extent): return false
		if _capture_mode != CaptureMode.TIMING:
			set_pan(0.5)
			await settle()
			if not save_frame(label + "-coast.png"): return false
	return true

func set_preset(preset: String) -> void:
	_profile.ApplyPreset(PRESETS[preset])
	_paint.Apply(_profile, 0.0)

func set_pan(phase: float) -> void:
	var yaw := deg_to_rad(PAN_SPAN_DEGREES * (phase - 0.5))
	_eye.global_transform = Transform3D(_centre.basis.rotated(Vector3.UP, yaw), _centre.origin)

func settle() -> void:
	for index in SETTLE_FRAMES:
		await RenderingServer.frame_post_draw

func measure(label: String, extent: Vector2i) -> bool:
	RenderingServer.call_on_render_thread(clear_timestamps)
	var wall := PackedFloat64Array()
	var start_ms := Time.get_unix_time_from_system() * MS_PER_SECOND
	var last := Time.get_ticks_usec()
	for index in _sample_count:
		set_pan(float(index) / (_sample_count - 1))
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_usec()
		wall.append((now - last) / US_PER_MS)
		last = now
		RenderingServer.call_on_render_thread(collect_timestamps)
	await RenderingServer.frame_post_draw
	_timing_mutex.lock()
	var ordered_gpu_samples := _timestamps.values()
	_timing_mutex.unlock()
	if ordered_gpu_samples.size() < _sample_count - 4: return fail("Incomplete GPU timestamps for " + label)
	return write_samples(label, extent, wall, ordered_gpu_samples, start_ms)

func clear_timestamps() -> void:
	_timing_mutex.lock()
	_timestamps.clear()
	_timing_mutex.unlock()

func collect_timestamps() -> void:
	var rd := RenderingServer.get_rendering_device()
	var times := {}
	for i in rd.get_captured_timestamps_count():
		var tag := rd.get_captured_timestamp_name(i)
		if tag in [BEGIN, END, _view_begin, _view_end]:
			times[tag] = rd.get_captured_timestamp_gpu_time(i)
	if times.size() != 4: return
	var oil: float = (times[END] - times[BEGIN]) / NS_PER_MS
	var viewport: float = (times[_view_end] - times[_view_begin]) / NS_PER_MS
	if oil <= 0.0 or viewport < oil: return
	_timing_mutex.lock()
	_timestamps[rd.get_captured_timestamps_frame()] = [oil, viewport]
	_timing_mutex.unlock()

func write_samples(label: String, extent: Vector2i, wall: PackedFloat64Array, gpu: Array, start_ms: float) -> bool:
	var file := FileAccess.open(_directory.path_join(label + ".json"), FileAccess.WRITE)
	if file == null: return fail("Cannot save timestamps for " + label)
	file.store_string(JSON.stringify({"size": [extent.x, extent.y], "msaa": root.msaa_3d,
		"wall_ms": Array(wall), "gpu_oil_and_viewport_ms": gpu, "device": RenderingServer.get_video_adapter_name(),
		"driver": RenderingServer.get_current_rendering_driver_name(), "pan_degrees": PAN_SPAN_DEGREES,
		"start_unix_ms": start_ms, "end_unix_ms": Time.get_unix_time_from_system() * MS_PER_SECOND}))
	print(label, " ", wall.size(), " draws, ", gpu.size(), " GPU timestamp pairs")
	return true

func capture_pan() -> bool:
	root.size = EXTENTS[0]
	set_preset(_fixture_preset)
	set_pan(0.0)
	await settle()
	for index in PAN_CAPTURE_FRAMES:
		set_pan(float(index) / (PAN_CAPTURE_FRAMES - 1))
		await RenderingServer.frame_post_draw
		if not save_frame("pan-%03d.png" % index): return false
	return true

func capture_fixture() -> bool:
	_eye = Camera3D.new()
	_eye.fov = 55.0
	root.add_child(_eye)
	_eye.make_current()
	var environment := Environment.new()
	environment.background_mode = Environment.BG_COLOR
	environment.background_color = Color(0.12, 0.16, 0.2)
	_eye.environment = environment
	_paint = PAINT.new()
	_eye.compositor = Compositor.new()
	_eye.compositor.compositor_effects = [_paint]
	set_preset(_fixture_preset)
	make_fixture()
	for extent: Vector2i in EXTENTS:
		root.size = extent
		await settle()
		if not save_frame(str(extent.y) + "-fixture.png"): return false
	_eye.compositor = null
	_paint.ReleaseOnRenderThread()
	await RenderingServer.frame_post_draw
	return true

func make_fixture() -> void:
	var checker := Shader.new()
	checker.code = """shader_type spatial;
		render_mode unshaded, cull_disabled, fog_disabled;
		uniform vec2 cells;
		void fragment() {
			vec2 tile = floor(UV * cells);
			float value = mod(tile.x + tile.y, 2.0);
			ALBEDO = mix(vec3(0.13, 0.24, 0.30), vec3(0.53, 0.61, 0.65), value);
		}"""
	var back := ShaderMaterial.new()
	back.shader = checker
	back.set_shader_parameter("cells", Vector2(155, 88))
	card(Vector3(0, 0, -45), Vector2(92, 52), back)
	var tip := StandardMaterial3D.new()
	tip.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	tip.albedo_color = Color(0.83, 0.27, 0.09)
	card(Vector3(-3, 0, -17), Vector2(0.09, 9), tip)
	var slope := back.duplicate() as ShaderMaterial
	slope.set_shader_parameter("cells", Vector2(54, 56))
	card(Vector3(5.4, -1.4, -22), Vector2(11, 31), slope).rotation_degrees.x = 83.0

func card(at: Vector3, extent: Vector2, material: Material) -> MeshInstance3D:
	var patch := MeshInstance3D.new()
	var quad := QuadMesh.new()
	quad.size = extent
	quad.material = material
	patch.mesh = quad
	patch.position = at
	root.add_child(patch)
	return patch

func save_frame(filename: String) -> bool:
	return _capture.WritePng(root, _directory.path_join(filename)) == OK or fail("Cannot save " + filename)

func fail(reason: String) -> bool:
	push_error(reason)
	quit(1)
	return false
