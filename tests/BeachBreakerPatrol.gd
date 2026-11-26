extends "res://tests/NativeBeachTiming.gd"

const STANCE := Vector2(-5.0, 33.5)
const FOCUS := Vector2(-14.0, 44.5)
const APPROACH_TARGET := Vector3(-10.0, 2.0, 63.0)
const MOTION_STRIDE := 3
const FROZEN_STRIDE := 45
const MIN_VISIBLE_SHARE := 0.01
const MIN_CHANGE := 8.0 / 255.0
const REPEAT_TOLERANCE := 2.0 / 255.0
var sdr := SDR_CAPTURE.new()
var peak_share := 0.0
var beach_pose: Transform3D

func run() -> void:
	if not configure(): return
	if run_kind != Run.REPLAY or shot_frames < 2 * FIXED_FPS:
		fail("Record at least two seconds with --mode=replay.")
		return
	if not set_beach_view(): return
	await draw_frames(warmup_frames)
	var ok := await record_breakers()
	for voice in game.find_children("*", "AudioStreamPlayer3D", true, false): voice.stop()
	for voice in game.find_children("*", "AudioStreamPlayer", true, false): voice.stop()
	water = null
	game.queue_free()
	await game.tree_exited
	await draw_frames(12)
	print("Peak repeatable contribution of the beach profile: %.2f%%" % (100.0 * peak_share))
	if ok and peak_share < MIN_VISIBLE_SHARE: ok = fail("The rolling face disappeared in the player view.")
	quit(0 if ok else 1)

func set_beach_view() -> bool:
	seed(40352)
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.size = size
	game = PATROL_SCENE.instantiate()
	root.add_child(game)
	station = game.get_node("WatchStation")
	place_player(game.get_node("Player"))
	if station.SetWeather(replay_sea) != OK or station.Clock.SetHour(10) != OK:
		return fail("Could not set the sea state and sun for the beach replay.")
	station.Clock.set_process(false)
	water = station.get_node("Weather/Sea").material_override
	return true

func place_player(player: CharacterBody3D) -> void:
	var stance := Vector3(STANCE.x, bed_y(STANCE) + PATROL_EYE_HEIGHT_M, STANCE.y)
	var focus := Vector3(FOCUS.x, bed_y(FOCUS) + 0.35, FOCUS.y)
	if "--view=approach" in OS.get_cmdline_user_args(): focus = APPROACH_TARGET
	beach_pose = Transform3D(Basis.IDENTITY, stance).looking_at(focus)
	var marker := Marker3D.new()
	game.add_child(marker)
	marker.global_transform = beach_pose
	marker.global_position -= Vector3.UP * PATROL_EYE_HEIGHT_M
	player.SpawnAt(marker)
	player.disable_mode = CollisionObject3D.DISABLE_MODE_KEEP_ACTIVE
	player.process_mode = Node.PROCESS_MODE_DISABLED
	eye = player.get_node("Lens")
	eye.global_transform = beach_pose
	eye.reset_physics_interpolation()
	eye.make_current()
	marker.queue_free()

func record_breakers() -> bool:
	var ribbons: MultiMeshInstance3D = station.get_node("Weather/Sea/CrestFronts/BeachRollers")
	var report := FileAccess.open(output + "/samples.csv", FileAccess.WRITE)
	if report == null: return fail("Could not open the beach sample report.")
	report.store_line("frame,wave_clock,first_wet_z,sea_height_z39,ribbon_segments")
	for frame in shot_frames:
		await RenderingServer.frame_post_draw
		if frame % MOTION_STRIDE != 0: continue
		if root.get_camera_3d() != eye or not eye.global_transform.is_equal_approx(beach_pose):
			return fail("The player camera left its fixed beach pose.")
		var shore := beach_intersection()
		if not shore.is_finite(): return false
		report.store_csv_line([str(frame), str(water.get_shader_parameter("wave_clock")), str(shore.y),
			str(station.SeaHeightAt(Vector2(-10, 39))), str(ribbons.multimesh.visible_instance_count)])
		if sdr.WritePng(root, "%s/patrol-%04d.png" % [output, frame]) != OK: return fail("Player capture failed.")
		if frame % FROZEN_STRIDE == 0 and not await measure_lip(ribbons, frame): return false
	report.close()
	return true

func measure_lip(ribbons: MultiMeshInstance3D, frame: int) -> bool:
	paused = true
	var rate := Engine.time_scale
	Engine.time_scale = 0.0
	var shots: Array[Image] = []
	for state in ["on", "off", "restored"]:
		ribbons.visible = state != "off"
		await draw_frames(3)
		var path := "%s/lip-%04d-%s.png" % [output, frame, state]
		if sdr.WritePng(root, path) != OK: return fail("Could not save " + path)
		shots.append(Image.load_from_file(path))
	Engine.time_scale = rate
	paused = false
	peak_share = maxf(peak_share, changed_share(shots))
	return true

func changed_share(shots: Array[Image]) -> float:
	var changed := 0
	var samples := 0
	for y in range(0, size.y, 3):
		for x in range(0, size.x, 3):
			var on := shots[0].get_pixel(x, y)
			var off := shots[1].get_pixel(x, y)
			var restored := shots[2].get_pixel(x, y)
			samples += 1
			if channel_delta(on, restored) <= REPEAT_TOLERANCE and channel_delta(restored, off) >= MIN_CHANGE: changed += 1
	return float(changed) / samples

func channel_delta(a: Color, b: Color) -> float:
	return maxf(absf(a.r - b.r), maxf(absf(a.g - b.g), absf(a.b - b.b)))
