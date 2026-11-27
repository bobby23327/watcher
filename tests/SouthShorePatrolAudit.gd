extends "res://tests/PatrolFrameAudit.gd"

const PATROL_SEED := 40352
const STARTING_FEET := Vector3(0.05, 2.28, 22.3)
const AIM_AT := Vector3(-6.0, 2.22, 52.0)
const SETTLED_EYE := Vector3(0.05, 3.472424, 22.3)
const EYE_TOLERANCE_M := 0.02
const REALTIME_EYE_TOLERANCE_M := 0.05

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
	# Wind at 20x can move the player away from the reference before sampling starts.
	await draw_frames(TIMING_RESIZE_SETTLE_FRAMES)
	return activate_capture_rate()

func measure_case() -> bool:
	if not player.is_physics_processing() or not player.is_on_floor():
		return fail("The south shore audit requires the active, grounded player.")
	var eye_tolerance := EYE_TOLERANCE_M if fixed_frame_clock else REALTIME_EYE_TOLERANCE_M
	if eye.global_position.distance_to(SETTLED_EYE) > eye_tolerance:
		return fail("The south shore audit did not settle at its recorded eye position: %s." % eye.global_position)
	return await super.measure_case()
