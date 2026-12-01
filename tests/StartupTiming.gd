extends SceneTree

const PATROL := "res://game/main.tscn"
const RENDER_TRACE_ARGUMENT := "--render-stages"
const POST_HANDOFF_DRAWS := 2
const RENDER_STAGES := [
	CompositorEffect.EFFECT_CALLBACK_TYPE_PRE_OPAQUE,
	CompositorEffect.EFFECT_CALLBACK_TYPE_POST_OPAQUE,
	CompositorEffect.EFFECT_CALLBACK_TYPE_POST_SKY,
	CompositorEffect.EFFECT_CALLBACK_TYPE_PRE_TRANSPARENT,
	CompositorEffect.EFFECT_CALLBACK_TYPE_POST_TRANSPARENT,
]
var entry: String
var trace_render := false
var loading_drawn := false
var assembly_drawn := false
var patrol_process_seen := false
var patrol_render_seen := false

class RenderMarker extends CompositorEffect:
	var boundary: String
	var effect_name: String
	var marked := false

	func _init(stage: EffectCallbackType, label: String, effect_label := "") -> void:
		effect_callback_type = stage
		boundary = label
		effect_name = effect_label

	func _render_callback(stage: int, _data: RenderData) -> void:
		if marked:
			return
		marked = true
		var time := Time.get_ticks_msec()
		if effect_name.is_empty():
			print("Startup compositor_stage=", stage, " boundary=", boundary, " engine_ms=", time)
		else:
			print("Startup compositor_effect=", effect_name, " boundary=", boundary, " engine_ms=", time)

func _initialize() -> void:
	measure.call_deferred()

func measure() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("StartupTiming requires a window and Forward+ to measure completed draws.")
		return
	entry = ProjectSettings.get_setting("application/run/main_scene")
	var arguments := OS.get_cmdline_user_args()
	trace_render = arguments.has(RENDER_TRACE_ARGUMENT)
	if arguments.has("--direct"):
		entry = PATROL
	print("Startup entry=", entry, " engine_ms=", Time.get_ticks_msec())
	scene_changed.connect(scene_ready)
	process_frame.connect(patrol_process)
	RenderingServer.frame_pre_draw.connect(patrol_render)
	if change_scene_to_file(entry) != OK:
		fail("Cannot open %s." % entry)
		return
	await wait_for_patrol_draw()
	if entry != PATROL and not (loading_drawn and assembly_drawn):
		fail("The loading stages must be visible before entering the patrol.")
		return
	if patrol_camera() == null:
		fail("The completed patrol frame requires the player's camera.")
		return
	print("Startup patrol_draw_ms=", Time.get_ticks_msec(),
		" mesh_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_MESH),
		" surface_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE),
		" draw_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW))
	if trace_render: await measure_handoff_draws()
	if arguments.has("--first-lighthouse-looks"):
		if not await measure_first_lighthouse_looks():
			return
	await release_patrol()
	quit()

func measure_handoff_draws() -> void:
	var previous := Time.get_ticks_msec()
	for frame in range(POST_HANDOFF_DRAWS):
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_msec()
		print("Startup handoff_draw=", frame + 1, " engine_ms=", now, " interval_ms=", now - previous,
			" surface_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE),
			" draw_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW),
			" specialization_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SPECIALIZATION))
		previous = now

func measure_first_lighthouse_looks() -> bool:
	var lens := patrol_camera()
	var camera := lens.duplicate(0) as Camera3D
	camera.current = false
	current_scene.add_child(camera)
	var tower := current_scene.get_node("WatchStation/LighthouseSite") as Node3D
	var puddle := tower.get_node("PorchPuddle") as Node3D
	var reflection := puddle.get_node("PlanarReflection") as SubViewport
	camera.make_current()
	await measure_first_view(camera, "tower_from_quay", lens.global_position, tower.to_global(Vector3(0, 12, 0)))
	var center := puddle.global_position
	var previous_pause := paused
	var puddle_mode := puddle.process_mode
	paused = true
	puddle.process_mode = Node.PROCESS_MODE_ALWAYS
	puddle.call("SetRainwater", 1.0, 0.0)
	await measure_first_view(camera, "porch_puddle", center + Vector3(0, 1.6, 2.5), center)
	var active := reflection.render_target_update_mode == SubViewport.UPDATE_ALWAYS and reflection.size == Vector2i(256, 256)
	puddle.process_mode = puddle_mode
	paused = previous_pause
	lens.make_current()
	camera.queue_free()
	if not active:
		fail("The first porch view must use the live 256-pixel mirror capture.")
	return active

func measure_first_view(camera: Camera3D, label: String, eye: Vector3, target: Vector3) -> void:
	var started := Time.get_ticks_msec()
	var surface := Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE)
	var draw := Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW)
	camera.look_at_from_position(eye, target)
	await process_frame
	await RenderingServer.frame_post_draw
	print("Startup first_look=", label, " interval_ms=", Time.get_ticks_msec() - started,
		" new_surface=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE) - surface,
		" new_draw=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW) - draw)

func wait_for_patrol_draw() -> void:
	while true:
		await RenderingServer.frame_post_draw
		if current_scene == null:
			continue
		if is_patrol_current():
			return
		if current_scene.scene_file_path == PATROL:
			continue
		if not loading_drawn:
			print("Startup loading_draw_ms=", Time.get_ticks_msec())
			loading_drawn = true
		if current_scene.preparing and not assembly_drawn:
			print("Startup assembly_draw_ms=", Time.get_ticks_msec())
			assembly_drawn = true

func scene_ready() -> void:
	if current_scene == null or current_scene.scene_file_path != PATROL:
		return
	print("Startup patrol_ready_ms=", Time.get_ticks_msec())
	if trace_render:
		install_render_markers(patrol_camera())

func patrol_camera() -> Camera3D:
	var camera := root.get_camera_3d()
	if camera != null and camera.name == &"Lens" and current_scene.is_ancestor_of(camera):
		return camera
	return null

func install_render_markers(lens: Camera3D) -> void:
	if lens == null or lens.compositor == null:
		fail("Startup render-stage timing requires the player's compositor.")
		return
	var effects := trace_post_sky_effects(lens.compositor.compositor_effects)
	for stage: CompositorEffect.EffectCallbackType in RENDER_STAGES:
		effects.push_front(RenderMarker.new(stage, "begin"))
		effects.push_back(RenderMarker.new(stage, "end"))
	var traced_compositor := Compositor.new()
	traced_compositor.compositor_effects = effects
	lens.compositor = traced_compositor
	var preview := current_scene.get_node_or_null("OpeningLighthouseCamera") as Camera3D
	if preview != null: preview.compositor = traced_compositor

func trace_post_sky_effects(original: Array[CompositorEffect]) -> Array[CompositorEffect]:
	var traced: Array[CompositorEffect] = []
	const POST_SKY := CompositorEffect.EFFECT_CALLBACK_TYPE_POST_SKY
	for effect in original:
		if effect == null or not effect.enabled or effect.effect_callback_type != POST_SKY:
			traced.push_back(effect)
			continue
		var script: Script = effect.get_script()
		var label := effect.get_class() if script == null else script.resource_path.get_file().get_basename()
		traced.push_back(RenderMarker.new(POST_SKY, "begin", label))
		traced.push_back(effect)
		traced.push_back(RenderMarker.new(POST_SKY, "end", label))
	return traced

func patrol_process() -> void:
	if patrol_process_seen or not is_patrol_current():
		return
	patrol_process_seen = true
	print("Startup patrol_process_ms=", Time.get_ticks_msec())

func patrol_render() -> void:
	if patrol_render_seen or not is_patrol_current():
		return
	patrol_render_seen = true
	print("Startup patrol_pre_draw_ms=", Time.get_ticks_msec())

func is_patrol_current() -> bool:
	return current_scene != null and current_scene.scene_file_path == PATROL and current_scene.OpeningComplete

func release_patrol() -> void:
	await process_frame
	for type in ["AudioStreamPlayer", "AudioStreamPlayer3D"]:
		for voice in current_scene.find_children("*", type, true, false):
			voice.stop()
	var game := current_scene
	game.queue_free()
	await game.tree_exited
	await create_timer(0.6, true, false, true).timeout

func fail(message: String) -> void:
	push_error(message)
	quit(1)
