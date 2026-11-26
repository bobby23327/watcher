extends SceneTree

const PATROL := "res://game/main.tscn"
var entry: String
var loading_drawn := false
var assembly_drawn := false

func _initialize() -> void:
	measure.call_deferred()

func measure() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("StartupTiming requires a window and Forward+ to measure completed draws.")
		return
	entry = ProjectSettings.get_setting("application/run/main_scene")
	if OS.get_cmdline_user_args().has("--direct"):
		entry = PATROL
	print("Startup entry=", entry, " engine_ms=", Time.get_ticks_msec())
	scene_changed.connect(scene_ready)
	if change_scene_to_file(entry) != OK:
		fail("Cannot open %s." % entry)
		return
	await wait_for_patrol_draw()
	if entry != PATROL and not (loading_drawn and assembly_drawn):
		fail("The loading stages must be visible before entering the patrol.")
		return
	if root.get_camera_3d() != current_scene.get_node("Player/Lens"):
		fail("The completed patrol frame requires the player's camera.")
		return
	print("Startup patrol_draw_ms=", Time.get_ticks_msec(),
		" mesh_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_MESH),
		" surface_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_SURFACE),
		" draw_pipelines=", Performance.get_monitor(Performance.PIPELINE_COMPILATIONS_DRAW))
	await release_patrol()
	quit()

func wait_for_patrol_draw() -> void:
	while true:
		await RenderingServer.frame_post_draw
		if current_scene == null:
			continue
		if current_scene.scene_file_path == PATROL:
			return
		if not loading_drawn:
			print("Startup loading_draw_ms=", Time.get_ticks_msec())
			loading_drawn = true
		if current_scene.preparing and not assembly_drawn:
			print("Startup assembly_draw_ms=", Time.get_ticks_msec())
			assembly_drawn = true

func scene_ready() -> void:
	if current_scene.scene_file_path == PATROL:
		print("Startup patrol_ready_ms=", Time.get_ticks_msec())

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
