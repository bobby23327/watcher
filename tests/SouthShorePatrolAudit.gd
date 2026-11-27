extends "res://tests/PatrolFrameAudit.gd"

const PATROL_SEED := 40352
const STARTING_FEET := Vector3(0.05, 2.28, 22.3)
const AIM_AT := Vector3(-6.0, 2.22, 52.0)
const SETTLED_EYE := Vector3(0.05, 3.472424, 22.3)
const EYE_TOLERANCE_M := 0.02
const FAST_FLOOR_WAIT_MSEC := 5000

func start_patrol() -> bool:
	seed(PATROL_SEED)
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	Engine.max_fps = 0
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.borderless = true
	root.size = size
	print("South shore assembly start ms=", Time.get_ticks_msec())
	game = PATROL_SCENE.instantiate()
	if not configure_patrol(game):
		game.free()
		return false
	game.set("VoyageSavePath", ProjectSettings.globalize_path(output.path_join("voyage-fixture.json")))
	game.get_node("SettingsPanel").set("ConfigPath", output.path_join("settings-fixture.cfg"))
	root.add_child(game)
	game.set_process_input(false)
	print("South shore assembly complete ms=", Time.get_ticks_msec())
	station = game.get_node("WatchStation")
	if station.SetWeather(replay_sea) != OK or station.Clock.SetHour(AFTERNOON_HOUR) != OK:
		return fail("Cannot configure the south shore sea and its time.")
	place_player(game.get_node("Player"))
	await draw_frames(1)
	print("South shore first draw ms=", Time.get_ticks_msec())
	await draw_frames(warmup_frames - 1)
	target = root
	return true

func place_player(observer: Node3D) -> void:
	eye = observer.get_node("Lens")
	eye.make_current()
	water = station.get_node("Weather/Sea").material_override
	var anchor := Marker3D.new()
	game.add_child(anchor)
	anchor.look_at_from_position(STARTING_FEET, AIM_AT)
	observer.SpawnAt(anchor)
	observer.SetControlled(true)
	observer.set_process_unhandled_input(false)
	anchor.queue_free()
	station.get_node("Submersion").CameraRelocated(eye)

func settle_capture() -> bool:
	await draw_frames(TIMING_RESIZE_SETTLE_FRAMES)
	if scenario != LoadCase.FAST: return true
	return await wait_for_fast_floor()

func wait_for_fast_floor() -> bool:
	# The voyage streamer can defer player control while the coast is still loading.
	var deadline := Time.get_ticks_msec() + FAST_FLOOR_WAIT_MSEC
	while not (player.is_physics_processing() and player.is_on_floor()):
		if Time.get_ticks_msec() >= deadline:
			return fail("The 20x player did not become active and grounded after the warm-up.")
		await RenderingServer.frame_post_draw
	return true

func measure_case() -> bool:
	if not player.is_physics_processing() or not player.is_on_floor():
		return fail("The south shore audit requires the active, grounded player.")
	if scenario != LoadCase.FAST and eye.global_position.distance_to(SETTLED_EYE) > EYE_TOLERANCE_M:
		return fail("The south shore audit did not settle at its recorded eye position: %s." % eye.global_position)
	return await super.measure_case()

func begin_capture() -> bool:
	if scenario == LoadCase.FAST and not (align_fast_start() and activate_capture_rate()): return false
	return super.begin_capture()

func align_fast_start() -> bool:
	if not player.is_on_floor(): return fail("The 20x patrol must start on the south shore floor.")
	# Warm-up uses wall time, so a gust can leave the grounded player off the common marker.
	player.global_position = Vector3(STARTING_FEET.x, player.global_position.y, STARTING_FEET.z)
	player.velocity = Vector3.ZERO
	player.reset_physics_interpolation()
	player.SetControlled(true)
	player.set_process_unhandled_input(false)
	station.get_node("Submersion").CameraRelocated(eye)
	if eye.global_position.distance_to(SETTLED_EYE) > EYE_TOLERANCE_M:
		return fail("Cannot align the 20x capture eye: %s." % eye.global_position)
	return true
