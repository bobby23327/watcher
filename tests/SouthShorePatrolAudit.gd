extends "res://tests/PatrolFrameAudit.gd"

const PATROL_SEED := 40352
const STARTING_FEET := Vector3(0.05, 2.28, 22.3)
const AIM_AT := Vector3(-6.0, 2.22, 52.0)
const SETTLED_EYE := Vector3(0.05, 3.919519, 22.3)
const EYE_TOLERANCE_M := 0.02
const MAX_HORIZONTAL_ALIGNMENT_M := 0.05
const FLOOR_WAIT_MSEC := 5000
const PEAK_MOVE_START_FRAME := 240
const PEAK_STRAFE_FRAMES := 32
const FAST := &"survey_fast"

var move_in_peak := false

func configure_patrol(patrol: Node3D) -> bool:
	move_in_peak = OS.get_cmdline_user_args().has("--move-peak=1")
	if move_in_peak and scenario != LoadCase.PEAK:
		return fail("Moving in peak conditions requires --case=peak.")
	return super.configure_patrol(patrol)

func drive_case(frame: int) -> bool:
	if not super.drive_case(frame):
		return false
	if not move_in_peak or frame < PEAK_MOVE_START_FRAME or (frame - PEAK_MOVE_START_FRAME) % PEAK_STRAFE_FRAMES != 0:
		return true
	var leg := floori(float(frame - PEAK_MOVE_START_FRAME) / PEAK_STRAFE_FRAMES)
	var toward_right := leg % 2 == 0
	Input.action_press(FAST)
	Input.action_release(WALK_LEFT if toward_right else WALK_RIGHT)
	Input.action_press(WALK_RIGHT if toward_right else WALK_LEFT)
	return true

func record_frame(frame: int, wall: float, drawn_usec: int) -> void:
	if move_in_peak:
		max_travel_m = maxf(max_travel_m, start_position.distance_to(player.global_position))
	super.record_frame(frame, wall, drawn_usec)

func validate_capture() -> bool:
	if move_in_peak:
		Input.action_release(FAST)
		Input.action_release(WALK_LEFT)
		Input.action_release(WALK_RIGHT)
		if max_travel_m <= MIN_PATROL_TRAVEL_M:
			return fail("The peak-wind patrol did not traverse the shore.")
		print("Peak patrol maximum travel m=", max_travel_m)
	return super.validate_capture()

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
	if not await wait_for_floor(): return false
	# Refresh the rendered eye after re-aligning the grounded body at the common marker.
	player.global_position = Vector3(STARTING_FEET.x, player.global_position.y, STARTING_FEET.z)
	player.velocity = Vector3.ZERO
	player.reset_physics_interpolation()
	await draw_frames(1)
	station.get_node("Submersion").CameraRelocated(eye)
	return true

func wait_for_floor() -> bool:
	# The voyage streamer can defer player control while the coast is still loading.
	var deadline := Time.get_ticks_msec() + FLOOR_WAIT_MSEC
	while not (player.is_physics_processing() and player.is_on_floor()):
		if Time.get_ticks_msec() >= deadline:
			return fail("The south shore player did not become active and grounded after the warm-up.")
		await RenderingServer.frame_post_draw
	return true

func begin_capture() -> bool:
	if not player.is_physics_processing() or not player.is_on_floor():
		return fail("The south shore audit requires the active, grounded player.")
	var drift := SETTLED_EYE - eye.global_position
	var horizontal := Vector3(drift.x, 0, drift.z)
	if horizontal.length() > MAX_HORIZONTAL_ALIGNMENT_M or absf(drift.y) > EYE_TOLERANCE_M:
		return fail("Cannot align the south shore capture eye: %s." % eye.global_position)
	# The draw after settling can advance physics again before the measurement begins.
	player.global_position += horizontal
	player.velocity = Vector3.ZERO
	player.reset_physics_interpolation()
	station.get_node("Submersion").CameraRelocated(eye)
	if eye.global_position.distance_to(SETTLED_EYE) > EYE_TOLERANCE_M:
		return fail("Cannot align the south shore capture eye: %s." % eye.global_position)
	return activate_capture_rate() and super.begin_capture()
