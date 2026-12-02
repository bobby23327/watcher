extends SceneTree

const PATROL := "res://game/main.tscn"
const LoadingScreen := preload("res://game/startup.gd")
const LOADING_SCREEN := ^"LoadingScreen"
const RENDER_TRACE_ARGUMENT := "--render-stages"
const POST_HANDOFF_DRAWS := 2
const MINIMUM_AUXILIARY_DRAWS := 3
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
var assembly_draws := 0
var first_frame_stage_drawn := false
var first_patrol_draw_covered := false
var auxiliary_draws := 0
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
	if not report_first_patrol_draw():
		return
	var handoff_valid := await verify_loading_handoff()
	if not handoff_valid:
		return
	await release_patrol()
	quit()

func report_first_patrol_draw() -> bool:
	if entry != PATROL and not (loading_drawn and assembly_drawn and first_frame_stage_drawn and first_patrol_draw_covered):
		fail("The loading stages must draw before the patrol and cover its first draw.")
		return false
	if entry != PATROL and auxiliary_draws < MINIMUM_AUXILIARY_DRAWS:
		fail("Auxiliary views must draw before the primary player view.")
		return false
	if patrol_camera() == null:
		fail("The completed patrol frame requires the player's camera.")
		return false
	print("Startup patrol_draw_ms=", Time.get_ticks_msec(),
		" mesh_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_MESH),
		" surface_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE),
		" draw_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW))
	return true

func verify_loading_handoff() -> bool:
	if trace_render:
		await measure_handoff_draws()
	else:
		await RenderingServer.frame_post_draw
	if current_scene.has_node(LOADING_SCREEN):
		fail("The loading screen must close after the first primary patrol frame.")
		return false
	return true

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

func wait_for_patrol_draw() -> void:
	while true:
		await RenderingServer.frame_post_draw
		if current_scene == null:
			continue
		var screen := current_scene.get_node_or_null(LOADING_SCREEN) as LoadingScreen
		if is_patrol_current():
			if is_drawing_auxiliary(screen):
				if not root.disable_3d:
					fail("The root 3D pass must wait for the auxiliary startup draws.")
					return
				auxiliary_draws += 1
				print("Startup auxiliary_draw=", auxiliary_draws, " engine_ms=", Time.get_ticks_msec())
				continue
			first_patrol_draw_covered = showing_first_frame_stage(screen)
			return
		record_loading_draw(screen)

func record_loading_draw(screen: LoadingScreen) -> void:
	if screen == null or not screen.visible:
		return
	if not loading_drawn:
		print("Startup loading_draw_ms=", Time.get_ticks_msec())
		loading_drawn = true
	if screen.stage == LoadingScreen.Stage.ASSEMBLING_SCENE:
		assembly_draws += 1
		if not assembly_drawn:
			print("Startup assembly_draw_ms=", Time.get_ticks_msec())
			assembly_drawn = true
	if showing_first_frame_stage(screen) and not first_frame_stage_drawn:
		print("Startup first_frame_stage_draw_ms=", Time.get_ticks_msec(), " assembly_draws=", assembly_draws)
		first_frame_stage_drawn = true

func showing_first_frame_stage(screen: LoadingScreen) -> bool:
	return screen != null and screen.visible and screen.stage == LoadingScreen.Stage.PREPARING_FIRST_FRAME

func is_drawing_auxiliary(screen: LoadingScreen) -> bool:
	return screen != null and screen.stage == LoadingScreen.Stage.DRAWING_AUXILIARY_VIEWS

func scene_ready() -> void:
	if not is_patrol_current():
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
	if is_drawing_auxiliary(current_scene.get_node_or_null(LOADING_SCREEN) as LoadingScreen):
		return
	patrol_render_seen = true
	print("Startup patrol_pre_draw_ms=", Time.get_ticks_msec())

func is_patrol_current() -> bool:
	return current_scene != null and current_scene.scene_file_path == PATROL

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
