extends "res://tests/NativeBeachTiming.gd"

enum ShoreView { ALONGSHORE, APPROACH, SHALLOWS, PROFILE, LOW_SIDE, BERTH_SIDE, BERTH_OBLIQUE }
enum RollerLayer { WATER, SPRAY, CROWN, IMPACT }
const SHORE_VIEWS := {"alongshore": ShoreView.ALONGSHORE, "approach": ShoreView.APPROACH, "shallows": ShoreView.SHALLOWS,
		"profile": ShoreView.PROFILE, "low-side": ShoreView.LOW_SIDE, "berth-side": ShoreView.BERTH_SIDE,
		"berth-oblique": ShoreView.BERTH_OBLIQUE}
const STANCE := Vector2(-5.0, 33.5)
const FOCUS := Vector2(-14.0, 44.5)
const APPROACH_TARGET := Vector3(-10.0, 2.0, 63.0)
const SHALLOWS_STANCE := Vector2(-8.0, 34.8)
const SHALLOWS_TARGET := Vector3(-5.7, 0.06, 36.7)
const PROFILE_STANCE := Vector2(-5.8, 33.3)
const PROFILE_TARGET := Vector3(-4.9, 0.35, 36.7)
const PROFILE_FOV_DEG := 48.0
const LOW_SIDE_LENS := Vector3(-8.2, 1.58, 34.4)
const LOW_SIDE_TARGET := Vector3(-3.5, 0.67, 38.3)
const BERTH_SIDE_LENS := Vector3(3.25, 0.74, 35.85)
const BERTH_SIDE_TARGET := Vector3(-0.62, -0.32, 35.20)
const BERTH_OBLIQUE_LENS := Vector3(-1.6, 1.48, 32.60)
const BERTH_OBLIQUE_TARGET := Vector3(-1.47, -0.49, 35.33)
const MOTION_STRIDE := 3
const FROZEN_STRIDE := 45
const MIN_VISIBLE_SHARE := 0.01
const MIN_CHANGE := 8.0 / 255.0
const REPEAT_TOLERANCE := 2.0 / 255.0
var sdr := SDR_CAPTURE.new()
var peak_share := 0.0
var peak_spray_share := 0.0
var beach_pose: Transform3D
var mesh_without_spray: ArrayMesh
var ocean_with_spill: Shader
var ocean_without_spill: Shader
var shore_view := ShoreView.ALONGSHORE

func run() -> void:
	if not configure() or not select_view(): return
	if run_kind != Run.REPLAY or shot_frames < 2 * FIXED_FPS:
		fail("Record at least two seconds with --mode=replay.")
		return
	if not set_beach_view(): return
	await draw_frames(warmup_frames)
	var ok := await record_breakers()
	await release_beach_scene()
	await draw_frames(12)
	print("Peak repeatable contribution of the beach profile: %.2f%%" % (100.0 * peak_share))
	if shore_view == ShoreView.SHALLOWS:
		print("Peak repeatable contribution of airborne spray: %.3f%%" % (100.0 * peak_spray_share))
		if ok and peak_spray_share <= 0.0: ok = fail("The shallow-water replay never resolved the airborne spray.")
	if ok and peak_share < MIN_VISIBLE_SHARE: ok = fail("The rolling face disappeared in the player view.")
	quit(0 if ok else 1)

func release_beach_scene() -> void:
	for voice in game.find_children("*", "AudioStreamPlayer3D", true, false): voice.stop()
	for voice in game.find_children("*", "AudioStreamPlayer", true, false): voice.stop()
	water = null
	game.queue_free()
	await game.tree_exited

func select_view() -> bool:
	for option in OS.get_cmdline_user_args():
		if not option.begins_with("--view="): continue
		var choice := option.trim_prefix("--view=")
		if not SHORE_VIEWS.has(choice): return fail("Unknown beach view: " + choice)
		shore_view = SHORE_VIEWS[choice]
	return true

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

func beach_camera_pose() -> Transform3D:
	if shore_view == ShoreView.LOW_SIDE: return Transform3D(Basis.IDENTITY, LOW_SIDE_LENS).looking_at(LOW_SIDE_TARGET)
	if shore_view == ShoreView.BERTH_SIDE: return Transform3D(Basis.IDENTITY, BERTH_SIDE_LENS).looking_at(BERTH_SIDE_TARGET)
	if shore_view == ShoreView.BERTH_OBLIQUE: return Transform3D(Basis.IDENTITY, BERTH_OBLIQUE_LENS).looking_at(BERTH_OBLIQUE_TARGET)
	var stance := Vector3(STANCE.x, bed_y(STANCE) + PATROL_EYE_HEIGHT_M, STANCE.y)
	var focus := Vector3(FOCUS.x, bed_y(FOCUS) + 0.35, FOCUS.y)
	if shore_view == ShoreView.APPROACH: focus = APPROACH_TARGET
	if shore_view == ShoreView.SHALLOWS:
		stance = Vector3(SHALLOWS_STANCE.x, bed_y(SHALLOWS_STANCE) + PATROL_EYE_HEIGHT_M, SHALLOWS_STANCE.y)
		focus = SHALLOWS_TARGET
	if shore_view == ShoreView.PROFILE:
		stance = Vector3(PROFILE_STANCE.x, bed_y(PROFILE_STANCE) + PATROL_EYE_HEIGHT_M, PROFILE_STANCE.y)
		focus = PROFILE_TARGET
	return Transform3D(Basis.IDENTITY, stance).looking_at(focus)

func uses_profile_lens() -> bool:
	return shore_view in [ShoreView.PROFILE, ShoreView.LOW_SIDE, ShoreView.BERTH_SIDE, ShoreView.BERTH_OBLIQUE]

func hold_profile_lens() -> void:
	if is_instance_valid(eye) and not is_equal_approx(eye.fov, PROFILE_FOV_DEG): eye.fov = PROFILE_FOV_DEG

func place_player(player: CharacterBody3D) -> void:
	beach_pose = beach_camera_pose()
	var marker := Marker3D.new()
	game.add_child(marker)
	marker.global_transform = beach_pose
	marker.global_position -= Vector3.UP * PATROL_EYE_HEIGHT_M
	player.SpawnAt(marker)
	player.disable_mode = CollisionObject3D.DISABLE_MODE_KEEP_ACTIVE
	player.process_mode = Node.PROCESS_MODE_DISABLED
	eye = player.get_node("Lens")
	if uses_profile_lens():
		# Storm head motion can restore its gameplay FOV between two frozen exposures.
		hold_profile_lens()
		RenderingServer.frame_pre_draw.connect(hold_profile_lens)
	eye.global_transform = beach_pose
	eye.reset_physics_interpolation()
	eye.make_current()
	marker.queue_free()

func record_breakers() -> bool:
	var ribbons: MultiMeshInstance3D = station.get_node("Weather/Sea/CrestFronts/BeachRollers")
	if replay_sea == ReplaySea.BREEZE and not prepare_spill_control(): return false
	if shore_view == ShoreView.SHALLOWS: mesh_without_spray = without_layer(ribbons.multimesh.mesh, RollerLayer.SPRAY)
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

func prepare_spill_control() -> bool:
	const SPILL_COVER := "spilling_foam(pat, spill)"
	ocean_with_spill = water.shader
	if not ocean_with_spill.code.contains(SPILL_COVER): return fail("The ocean no longer exposes the spilling foam contribution.")
	ocean_without_spill = Shader.new()
	ocean_without_spill.code = ocean_with_spill.code.replace(SPILL_COVER, "vec2(0.0)")
	return true

func without_layer(mesh: ArrayMesh, removed: RollerLayer) -> ArrayMesh:
	var arrays := mesh.surface_get_arrays(0)
	var positions: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var kept_indices := PackedInt32Array()
	for index in arrays[Mesh.ARRAY_INDEX]:
		if positions[index].y != float(removed): kept_indices.append(index)
	arrays[Mesh.ARRAY_INDEX] = kept_indices
	var surface := ArrayMesh.new()
	surface.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return surface

func measure_lip(ribbons: MultiMeshInstance3D, frame: int) -> bool:
	paused = true
	var rate := Engine.time_scale
	Engine.time_scale = 0.0
	var shots: Array[Image] = []
	var full_mesh := ribbons.multimesh.mesh
	var states := ["on", "off", "restored"]
	if mesh_without_spray != null: states.append("water")
	for state in states:
		if ocean_without_spill != null and not select_surface(ocean_without_spill if state == "off" else ocean_with_spill): return false
		ribbons.visible = state != "off"
		ribbons.multimesh.mesh = mesh_without_spray if state == "water" else full_mesh
		await draw_frames(3)
		var path := "%s/lip-%04d-%s.png" % [output, frame, state]
		if sdr.WritePng(root, path) != OK: return fail("Could not save " + path)
		shots.append(Image.load_from_file(path))
	ribbons.multimesh.mesh = full_mesh
	Engine.time_scale = rate
	paused = false
	peak_share = maxf(peak_share, changed_share(shots[0], shots[1], shots[2]))
	if mesh_without_spray != null: peak_spray_share = maxf(peak_spray_share, changed_share(shots[0], shots[3], shots[2]))
	return true

func changed_share(full: Image, removed: Image, repeat: Image) -> float:
	var changed := 0
	var samples := 0
	for y in range(0, size.y, 3):
		for x in range(0, size.x, 3):
			var on := full.get_pixel(x, y)
			var off := removed.get_pixel(x, y)
			var restored := repeat.get_pixel(x, y)
			samples += 1
			if channel_delta(on, restored) <= REPEAT_TOLERANCE and channel_delta(restored, off) >= MIN_CHANGE: changed += 1
	return float(changed) / samples

func channel_delta(a: Color, b: Color) -> float:
	return maxf(absf(a.r - b.r), maxf(absf(a.g - b.g), absf(a.b - b.b)))
