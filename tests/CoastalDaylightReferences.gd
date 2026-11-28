extends SceneTree

const PATROL := "res://game/main.tscn"
const SDR := preload("res://tests/SdrReferenceCapture.cs")
const FRAME_SIZE := Vector2i(1280, 720)
const OUTPUT_ROOT := "res://.godot/coastal-daylight/"
const SEA_EYE := Vector3(24, 22, 211)
const SEA_TARGET := Vector3(-25, 36, -8)
const HARBOUR_EYE := Vector3(-44, 11, 69)
const HARBOUR_TARGET := Vector3(-30, 34, -4)
const EAST_EYE := Vector3(154, 31, 48)
const EAST_TARGET := Vector3(-22, 34, 4)
const WEST_EYE := Vector3(-191, 27, -51)
const WEST_TARGET := Vector3(-24, 34, 0)
enum Preset { BREEZE, SQUALL, CALM, SUPERCELL, MAMMATUS, SHOWER }

var station: Node
var clock_node: Node
var lens: Camera3D
var directory: String
var sdr := SDR.new()

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 1 or args[0] not in ["before", "after"] or RenderingServer.get_rendering_device() == null:
		fail("Use Forward+ and pass -- before or -- after.")
		return
	directory = OUTPUT_ROOT + args[0]
	if DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(directory)) != OK:
		fail("Cannot create " + directory)
		return
	var patrol := prepare_patrol()
	if not await stage(Preset.BREEZE): return
	for hour: float in [7.35, 9.5, 12.0, 15.0, 16.65, 17.55, 0.0]:
		if not await shoot("sea-%04d" % roundi(hour * 60), hour, SEA_EYE, SEA_TARGET): return
	if not await shoot("sunrise", 7.35, WEST_EYE, WEST_TARGET): return
	if not await shoot("harbour-noon", 12.0, HARBOUR_EYE, HARBOUR_TARGET): return
	if not await shoot("sunset", 16.65, EAST_EYE, EAST_TARGET): return
	if not await capture_cloud_layers(patrol): return
	if not await capture_weather(): return
	patrol.queue_free()
	await patrol.tree_exited
	quit()

func create_patrol(voyage_save: String = "") -> Node:
	seed(56281)
	root.hdr_output_requested = false
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.size = FRAME_SIZE
	var patrol: Node = load(PATROL).instantiate()
	patrol.EnableVoyage = not voyage_save.is_empty()
	if patrol.EnableVoyage: patrol.VoyageSavePath = voyage_save
	patrol.StreamStationRegions = false
	patrol.SuspendOnFocusLoss = false
	station = patrol.get_node("WatchStation")
	station.InitialProcess = null
	station.InitialPreset = Preset.BREEZE
	root.add_child(patrol)
	for layer in patrol.find_children("*", "CanvasLayer", true, false):
		if layer.name != &"PaintFinish": layer.hide()
	clock_node = station.get_node("Weather/Clock")
	return patrol

func prepare_patrol() -> Node:
	var patrol := create_patrol()
	var player := patrol.get_node("Player")
	player.process_mode = Node.PROCESS_MODE_DISABLED
	player.hide()
	lens = Camera3D.new()
	lens.compositor = patrol.BaseCompositor
	lens.fov = 63.0
	patrol.add_child(lens)
	lens.look_at_from_position(SEA_EYE, SEA_TARGET)
	lens.make_current()
	return patrol

func stage(preset: Preset) -> bool:
	if station.SetWeatherPreset(preset) != OK or clock_node.SetRateMultiplier(20.0) != OK:
		return fail("Cannot start weather preview %s." % preset)
	# Use a fixed simulation step for identical cloud, wave and weather evolution in each run.
	var frames := 48
	if preset == Preset.MAMMATUS:
		frames = roundi(station.get_node("Weather").MammatusBuildSeconds * 0.94 * 60.0 / 20.0)
	for frame in frames:
		await RenderingServer.frame_post_draw
	# The opening lightning cue advances on island time, but eye adaptation recovers on frame time.
	if preset in [Preset.SQUALL, Preset.SHOWER, Preset.SUPERCELL]:
		if clock_node.SetRateMultiplier(0.01) != OK: return fail("Cannot settle storm exposure.")
		for frame in 155: await RenderingServer.frame_post_draw
	return clock_node.SetRateMultiplier(0.0) == OK or fail("Cannot hold the environment.")

func capture_weather() -> bool:
	for preset: Preset in [Preset.SQUALL, Preset.CALM, Preset.SHOWER, Preset.SUPERCELL, Preset.MAMMATUS]:
		if not await stage(preset): return false
		var label: String = Preset.keys()[preset].to_lower()
		if not await shoot(label, 14.5, SEA_EYE, SEA_TARGET): return false
		if preset == Preset.SQUALL and not await shoot("squall-harbour", 14.5, HARBOUR_EYE, HARBOUR_TARGET): return false
		if preset == Preset.SHOWER or preset == Preset.SUPERCELL:
			var sky: ShaderMaterial = station.get_node("Weather/MaritimeAir").environment.sky.sky_material
			var cell: Vector4 = sky.get_shader_parameter("storm_cell")
			var bearing := Vector3(cell.x, 0.0, cell.y).normalized()
			if bearing.is_zero_approx(): return fail("Missing storm bearing for " + label)
			var eye := SEA_EYE + Vector3.UP * 14.0
			if not await shoot(label + "-sea", 14.5, eye, eye + bearing * 100.0 + Vector3.UP * 18.0): return false
	return true

func capture_cloud_layers(patrol: Node) -> bool:
	var air := station.get_node("Weather/MaritimeAir")
	var sky: ShaderMaterial = air.environment.sky.sky_material
	var clouds: CompositorEffect
	for effect: CompositorEffect in lens.compositor.compositor_effects:
		if effect.get_script().resource_path.ends_with("/CloudRenderEffect.cs"): clouds = effect
	if clouds == null: return fail("Missing the normal cloud compositor.")
	var aim := SEA_TARGET + Vector3.UP * 50.0
	if not await shoot("cloud-painted", 12.0, SEA_EYE, aim): return false
	for frame in 8:
		await RenderingServer.frame_post_draw
		if sdr.WritePng(root, directory.path_join("cloud-frame-%02d.png" % frame)) != OK:
			return fail("Cannot capture consecutive cloud frames.")
	patrol.Paint.enabled = false
	if not await shoot("cloud-composited", 12.0, SEA_EYE, aim): return false
	clouds.enabled = false
	sky.set_shader_parameter("compositor_clouds", false)
	if not await shoot("cloud-native", 12.0, SEA_EYE, aim): return false
	sky.set_shader_parameter("compositor_clouds", true)
	clouds.enabled = true
	patrol.Paint.enabled = true
	return true

func shoot(label: String, hour: float, eye: Vector3, target: Vector3) -> bool:
	if clock_node.SetHour(hour) != OK: return fail("Cannot set hour for " + label)
	lens.look_at_from_position(eye, target)
	lens.reset_physics_interpolation()
	var submersion := station.get_node("Submersion")
	submersion.CameraRelocated(lens)
	return await capture_lens(label)

func capture_lens(label: String) -> bool:
	var submersion := station.get_node("Submersion")
	for frame in 30:
		await RenderingServer.frame_post_draw
	if root.get_camera_3d() != lens or root.get_texture().get_size() != Vector2(FRAME_SIZE):
		return fail("Unexpected patrol lens or render size.")
	if submersion.IsSubmerged: return fail("Review lens below the water at " + label)
	var result: Error = sdr.WritePng(root, directory.path_join(label + ".png"))
	if result != OK: return fail("Cannot write " + label)
	print("Coastal daylight ", label, " altitude=", rad_to_deg(asin(clock_node.SunDirection().y)),
			" eye=", lens.get_camera_transform().origin, " immersed=", submersion.IsSubmerged)
	return true

func fail(message: String) -> bool:
	push_error(message)
	quit(1)
	return false
