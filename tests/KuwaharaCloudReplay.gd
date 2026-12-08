extends "res://tests/OilPaintComparison.gd"

const PATROL := preload("res://game/main.tscn")
const CAPTURE_SIZE := Vector2i(1920, 1080)
const CAPTURE_FEET := Vector3(0.05, 2.28, 22.3)
const CAPTURE_AIM := Vector3(-6.0, 4.6, 52.0)
const PATROL_SEED := 40352
const SEA_BREEZE := 0
const PATROL_WARMUP_FRAMES := 60
const PROGRAM_PATH := "res://world/materials/oil_paint/oil_paint.glsl"

var _reference: RDShaderFile

func run() -> void:
	if not configure(): return
	root.size = CAPTURE_SIZE
	root.hdr_output_requested = false
	var patrol := await start_patrol()
	if patrol == null: return
	if _reference != null:
		if not await measure_shader_pair(): return
	elif not write_view() or not await capture_presets(): return
	await release_patrol(patrol)
	quit()

func configure() -> bool:
	var args := OS.get_cmdline_user_args()
	if args.size() != 6: return configure_args(args)
	if args[2] != "timing": return fail("A reference shader is only used in timing mode.")
	_reference = ResourceLoader.load(args[5], "RDShaderFile") as RDShaderFile
	if _reference == null: return fail("Expected an imported RDShaderFile reference: " + args[5])
	args.resize(5)
	return configure_args(args)

func measure_shader_pair() -> bool:
	var program := ResourceLoader.load(PROGRAM_PATH, "RDShaderFile") as RDShaderFile
	if program == null: return fail("The production oil paint shader must be imported before timing.")
	var candidate := program.get_spirv()
	var reference := _reference.get_spirv()
	var stage := RenderingDevice.SHADER_STAGE_COMPUTE
	if reference == null or candidate == null or reference.get_stage_bytecode(stage).is_empty() \
			or candidate.get_stage_bytecode(stage).is_empty() \
			or reference.get_stage_bytecode(stage) == candidate.get_stage_bytecode(stage):
		return fail("The paired run requires two different compute shader binaries.")
	var output := _directory
	for label in ["A1", "B1", "B2", "A2"]:
		_directory = output.path_join(label)
		if DirAccess.make_dir_recursive_absolute(_directory) != OK: return fail("Cannot create " + _directory)
		await switch_shader(program, reference if label.begins_with("A") else candidate)
		if not write_view() or not await capture_presets(): return false
		set_pan(0.5)
		await settle()
		if not save_frame("landscape-probe.png"): return false
	await switch_shader(program, candidate)
	return true

func switch_shader(program: RDShaderFile, bytecode: RDShaderSPIRV) -> void:
	# Leave the player compositor and render target in place while rebuilding its kernel.
	_paint.enabled = false
	await RenderingServer.frame_post_draw
	_paint.ReleaseOnRenderThread()
	RenderingServer.call_on_render_thread(func(): program.set_bytecode(bytecode))
	await RenderingServer.frame_post_draw
	_paint.enabled = true

func start_patrol() -> Node3D:
	seed(PATROL_SEED)
	var patrol := PATROL.instantiate()
	patrol.SuspendOnFocusLoss = false
	patrol.VoyageSavePath = ProjectSettings.globalize_path(_directory.path_join("voyage-fixture.json"))
	patrol.get_node("SettingsPanel").ConfigPath = _directory.path_join("settings-fixture.cfg")
	root.add_child(patrol)
	patrol.set_process_input(false)
	var station: Node3D = patrol.Station
	if station.SetWeather(SEA_BREEZE) != OK or station.Clock.SetHour(FROZEN_HOUR) != OK \
			or station.Clock.SetRateMultiplier(0.0) != OK:
		fail("Cannot freeze the patrol weather and island time.")
		return null
	var player: Node3D = patrol.Player
	spawn_at_shore(patrol, player)
	for frame in PATROL_WARMUP_FRAMES:
		await RenderingServer.frame_post_draw
	if not player.is_on_floor():
		fail("The shore camera must settle on the patrol route.")
		return null
	player.SetControlled(false, false)
	player.process_mode = Node.PROCESS_MODE_DISABLED
	_centre = _eye.global_transform
	return patrol if verify_view() and attach_timing_markers() else null

func spawn_at_shore(patrol: Node3D, player: Node3D) -> void:
	var marker := Marker3D.new()
	patrol.add_child(marker)
	marker.look_at_from_position(CAPTURE_FEET, CAPTURE_AIM)
	player.SpawnAt(marker)
	player.SetControlled(true, false)
	player.set_process_unhandled_input(false)
	marker.queue_free()
	_eye = player.Lens
	_eye.physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF
	_eye.make_current()
	patrol.Station.get_node("Submersion").CameraRelocated(_eye)

func verify_view() -> bool:
	if root.get_texture().get_size() != Vector2(CAPTURE_SIZE) or root.scaling_3d_scale != 1.0 \
			or root.msaa_3d != Viewport.MSAA_2X or root.get_camera_3d() != _eye or _eye.compositor == null:
		return fail("Expected the current patrol lens at native 1080p with 2× MSAA.")
	return true

func write_view() -> bool:
	var file := FileAccess.open(_directory.path_join("view.json"), FileAccess.WRITE)
	if file == null: return fail("Cannot save the patrol camera settings.")
	var eye := _centre.origin
	file.store_string(JSON.stringify({"width": CAPTURE_SIZE.x, "height": CAPTURE_SIZE.y, "fov": _eye.fov,
		"eye": [eye.x, eye.y, eye.z], "look": str(-_centre.basis.z), "pan_span": PAN_SPAN_DEGREES,
		"pan_frames": PAN_CAPTURE_FRAMES, "hour": FROZEN_HOUR, "seed": PATROL_SEED}))
	return true

func capture_presets() -> bool:
	if _capture_mode != CaptureMode.TIMING and not await capture_unpainted(): return false
	for preset: String in PRESETS:
		set_preset(preset)
		set_pan(0.5)
		await settle()
		if _capture_mode != CaptureMode.STILLS and not await measure(preset, CAPTURE_SIZE): return false
		if _capture_mode == CaptureMode.TIMING: continue
		set_pan(0.5)
		await settle()
		if not save_frame(preset + ".png"): return false
		if _capture_mode == CaptureMode.IMAGES and not await capture_cloud_pan(preset): return false
	return true

func capture_unpainted() -> bool:
	_profile.ApplyPreset(Preset.EVERYDAY)
	if _profile.SetAmount("strength", 0.0) != OK: return fail("Cannot capture the unpainted reference.")
	_paint.Apply(_profile, 0.0)
	await settle()
	return save_frame("unpainted.png")

func set_pan(phase: float) -> void:
	var yaw := deg_to_rad(PAN_SPAN_DEGREES * (phase - 0.5))
	_eye.global_transform = Transform3D(_centre.basis * Basis(Vector3.UP, yaw), _centre.origin)
	_eye.force_update_transform()

func capture_cloud_pan(preset: String) -> bool:
	set_pan(0.0)
	await settle()
	for index in PAN_CAPTURE_FRAMES:
		set_pan(float(index) / (PAN_CAPTURE_FRAMES - 1))
		await RenderingServer.frame_post_draw
		if not save_frame("%s-pan-%03d.png" % [preset, index]): return false
	return true

func release_patrol(patrol: Node3D) -> void:
	for type in [&"AudioStreamPlayer3D", &"AudioStreamPlayer"]:
		for voice in patrol.find_children("*", type, true, false): voice.stop()
	patrol.queue_free()
	await patrol.tree_exited
	await RenderingServer.frame_post_draw
