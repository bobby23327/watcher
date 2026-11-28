extends SceneTree

const SDR_CAPTURE := preload("res://tests/SdrReferenceCapture.cs")
const MIST := preload("res://world/weather/fog/shelf_sea_mist.tscn")
const FRAME_SIZE := Vector2i(400, 220)
const PHASE := Vector4(0, 0, 18, 0.37)
const FRONT := Vector4(1, 0, 2, 1)
const CLEAR := Vector4(1, 0, -2, 1)
const REBASE_M := Vector3(2048, 0, -1024)
const STEP_SECONDS := 1.4
const TIMING_SIZE := Vector2i(1920, 1080)
const TIMING_WARMUP := 48
const TIMING_FRAMES := 120
const MIST_ROUNDS := [false, true, true, false, true, false, false, true]
# Clear air around the middle of the cone excludes the lamp and the unlit border.
const BEAM_AIR := Rect2i(52, 76, 278, 70)

var scene := Node3D.new()
var camera := Camera3D.new()
var lamp := SpotLight3D.new()
var mist := MIST.instantiate() as FogVolume
var cover := MeshInstance3D.new()

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	if RenderingServer.get_rendering_device() == null or RenderingServer.get_current_rendering_method() != "forward_plus":
		fail("The shelf sea mist test needs Forward+ volumetric lighting.")
		return
	prepare_scene()
	var vapor: Texture2D = mist.material.get_shader_parameter(&"shelf_vapor")
	if vapor.get_image() == null:
		await vapor.changed
	var args := OS.get_cmdline_user_args()
	if args.size() == 2 and args[0] == "timing":
		await time_mist(args[1])
	elif args.is_empty() or args == PackedStringArray(["--capture"]):
		await verify_scattering()
	else:
		fail("Use --capture or timing <output.csv>.")

func verify_scattering() -> void:
	var clear := await capture(CLEAR, PHASE, "shelf-mist-clear")
	var lit := await capture(FRONT, PHASE, "shelf-mist-lit")
	var second := PHASE
	second.z += STEP_SECONDS
	var advanced := await capture(FRONT, second, "shelf-mist-advected")
	var changes := measure(clear, lit, advanced)
	var blocked := await verify_occlusion(lit)
	var drift_error := await verify_rebase(lit)
	lamp.visible = false
	var dark := await capture(FRONT, Vector4(REBASE_M.x / 1000.0, REBASE_M.z / 1000.0, PHASE.z, PHASE.w))
	var darkness := mean_difference(dark, clear)
	print("Shelf mist light / wind-motion / occluder / rebase / dark: ", changes, " / ", blocked, " / ", drift_error, " / ", darkness)
	if changes.x <= 0.004 or changes.y <= 0.001 or blocked > 0.08 * changes.x or drift_error > 0.18 * changes.y or darkness > 0.001:
		fail("The sea mist must scatter local light, move through the beam, disappear behind solid geometry and survive a voyage origin shift.")
		return
	quit()

func time_mist(path: String) -> void:
	var file := FileAccess.open(path, FileAccess.WRITE)
	if file == null:
		fail("Cannot write mist timings to " + path)
		return
	root.size = TIMING_SIZE
	root.msaa_3d = Viewport.MSAA_2X
	camera.environment.volumetric_fog_length = 112.0
	camera.environment.volumetric_fog_temporal_reprojection_enabled = true
	mist.material.set_shader_parameter(&"cloud_wall_front", FRONT)
	var viewport := root.get_viewport_rid()
	RenderingServer.viewport_set_measure_render_time(viewport, true)
	file.store_line("round,mist_visible,frame,root_gpu_ms")
	for index in MIST_ROUNDS.size():
		mist.visible = MIST_ROUNDS[index]
		var samples := await time_mist_round(viewport)
		if samples.is_empty():
			fail("Missing native 1080p GPU samples for the shelf sea mist.")
			return
		for frame in samples.size():
			file.store_line("%d,%d,%d,%.6f" % [index + 1, int(mist.visible), frame, samples[frame]])
	file.close()
	print("Recorded eight interleaved mist rounds at ", root.get_texture().get_size(), " in ", path)
	quit()

func time_mist_round(viewport: RID) -> PackedFloat64Array:
	var samples := PackedFloat64Array()
	for frame in TIMING_WARMUP + TIMING_FRAMES:
		var motion := PHASE
		motion.z += frame / 60.0
		mist.material.set_shader_parameter(&"cloud_wall_motion", motion)
		await RenderingServer.frame_post_draw
		if frame < TIMING_WARMUP: continue
		var gpu_ms := RenderingServer.viewport_get_measured_render_time_gpu(viewport)
		if gpu_ms <= 0.0 or Vector2i(root.get_texture().get_size()) != TIMING_SIZE:
			return PackedFloat64Array()
		samples.append(gpu_ms)
	return samples

func prepare_scene() -> void:
	root.size = FRAME_SIZE
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.hdr_output_requested = false
	root.add_child(scene)
	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color.BLACK
	env.ambient_light_source = Environment.AMBIENT_SOURCE_DISABLED
	env.reflected_light_source = Environment.REFLECTION_SOURCE_DISABLED
	env.volumetric_fog_enabled = true
	env.volumetric_fog_density = 0.0
	env.volumetric_fog_length = 85.0
	env.volumetric_fog_ambient_inject = 0.0
	env.volumetric_fog_temporal_reprojection_enabled = false
	camera.environment = env
	scene.add_child(camera)
	camera.look_at_from_position(Vector3(0, 1.8, 9), Vector3(0, 3.5, -17))
	camera.make_current()
	scene.add_child(lamp)
	lamp.look_at_from_position(Vector3(-14, 3.22, -13), Vector3(18, 3.45, -21))
	lamp.spot_angle = 13.0
	lamp.spot_range = 65.0
	lamp.spot_attenuation = 0.5
	lamp.spot_angle_attenuation = 0.85
	lamp.light_color = Color(1.0, 0.97, 0.91)
	lamp.light_energy = 12.0
	lamp.light_volumetric_fog_energy = 1.7
	lamp.shadow_enabled = true
	scene.add_child(mist)
	mist.global_position = Vector3(0, 14, -32)
	mist.visible = true
	prepare_occluder()

func prepare_occluder() -> void:
	var quad := QuadMesh.new()
	quad.size = Vector2(4, 4)
	cover.mesh = quad
	var ink := StandardMaterial3D.new()
	ink.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	ink.albedo_color = Color.BLACK
	cover.material_override = ink
	scene.add_child(cover)
	cover.global_transform = camera.global_transform.translated_local(Vector3(0, 0, -0.35))
	cover.visible = false

func capture(front: Vector4, motion: Vector4, stem := "") -> Image:
	mist.material.set_shader_parameter(&"cloud_wall_front", front)
	mist.material.set_shader_parameter(&"cloud_wall_motion", motion)
	for frame in 3:
		await RenderingServer.frame_post_draw
	if not stem.is_empty() and "--capture" in OS.get_cmdline_user_args():
		var path := "res://.godot/" + stem + ".png"
		if SDR_CAPTURE.new().WritePng(root, path) != OK:
			fail("Could not capture " + path)
	return root.get_texture().get_image()

func measure(clear: Image, lit: Image, advanced: Image) -> Vector2:
	return Vector2(mean_difference(clear, lit), mean_difference(lit, advanced))

func verify_occlusion(lit: Image) -> float:
	cover.visible = true
	var blocked := await capture(FRONT, PHASE)
	cover.visible = false
	var black := Image.create_empty(lit.get_width(), lit.get_height(), false, Image.FORMAT_RGB8)
	black.fill(Color.BLACK)
	return mean_difference(blocked, black)

func verify_rebase(lit: Image) -> float:
	scene.position = -REBASE_M
	# A top-level FogVolume moves with the observer's snapped render window.
	mist.global_position -= REBASE_M
	var front := FRONT
	front.z -= REBASE_M.x / 1000.0
	var motion := Vector4(REBASE_M.x / 1000.0, REBASE_M.z / 1000.0, PHASE.z, PHASE.w)
	var rebased := await capture(front, motion)
	return mean_difference(lit, rebased)

func mean_difference(a: Image, b: Image) -> float:
	var total := 0.0
	for y in range(BEAM_AIR.position.y, BEAM_AIR.end.y, 2):
		for x in range(BEAM_AIR.position.x, BEAM_AIR.end.x, 2):
			total += absf(a.get_pixel(x, y).get_luminance() - b.get_pixel(x, y).get_luminance())
	return 4.0 * total / BEAM_AIR.get_area()

func fail(message: String) -> void:
	push_error(message)
	quit(1)
