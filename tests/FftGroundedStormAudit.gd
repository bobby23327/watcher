extends "res://tests/SouthShorePatrolAudit.gd"

const MAX_WIND_M_S := 40.0
const WIND_FROM_DEGREES := 230.0
const HALF_RAIN_MM_H := 50.0
const THUNDERSHOWER := 5
const SETTLE_MS := 15000
const ROUTE_LEG_START := 3
const SEA_TARGET := Vector3(-5.0, 0.0, 58.0)
const MAX_YARD_OFFSET_M := 2.0
const FFT_COLUMNS := ["fft_worker_us", "fft_wait_us", "fft_pack_us", "fft_texture_update_us",
	"fft_texture_copy_us", "fft_preblend_submit_us", "fft_publications"]
var authored_stance := Vector3.ZERO
var off_floor_frames := 0
var max_yard_offset_m := 0.0

func place_player(observer: Node3D) -> void:
	eye = observer.get_node("Lens")
	eye.make_current()
	water = station.get_node("Weather/Sea").material_override
	var anchor := Marker3D.new()
	game.add_child(anchor)
	var island := station.get_node("BasaltIsland") as Node3D
	var route: PackedVector3Array = island.get("Layout")["summit_route"]
	authored_stance = island.to_global(route[ROUTE_LEG_START].lerp(route[ROUTE_LEG_START + 1], 0.5))
	anchor.look_at_from_position(authored_stance + Vector3.UP * 0.25, SEA_TARGET)
	observer.SpawnAt(anchor)
	observer.SetControlled(true, false)
	observer.set_process_unhandled_input(false)
	anchor.queue_free()
	station.get_node("Submersion").CameraRelocated(eye)

func place_on_collision_floor() -> bool:
	var body := player as CharacterBody3D
	var upper := authored_stance + Vector3.UP * 1.5
	var lower := authored_stance - Vector3.UP * 1.5
	var query := PhysicsRayQueryParameters3D.create(upper, lower, body.collision_mask, [body.get_rid()])
	var hit := body.get_world_3d().direct_space_state.intersect_ray(query)
	if hit.is_empty() or hit.normal.y < 0.82:
		return fail("The WATCH summit route must provide walkable collision at the audit position.")
	var floor_position: Vector3 = hit.position
	var collider: Node = hit.collider
	print("GROUND_STORM_FLOOR hit=", floor_position, " normal=", hit.normal, " body=", collider.get_path())
	var anchor := Marker3D.new()
	game.add_child(anchor)
	anchor.look_at_from_position(floor_position + Vector3.UP * 0.35, SEA_TARGET)
	body.SpawnAt(anchor)
	body.SetControlled(true, false)
	body.set_process_unhandled_input(false)
	anchor.queue_free()
	station.get_node("Submersion").CameraRelocated(eye)
	return true

func run() -> void:
	if not configure(): return
	if counters.UsesFixedFrameClock():
		fail("The grounded F2 audit requires real elapsed time.")
		return
	scenario = LoadCase.STORM
	scene = Scene.PATROL
	beach_camera = BeachCamera.PLAYER
	replay_sea = ReplaySea.BREEZE
	if not await start_patrol() or not check_native_target(): return
	viewport_rid = root.get_viewport_rid()
	RenderingServer.viewport_set_measure_render_time(viewport_rid, true)
	RenderingServer.frame_pre_draw.connect(mark_render_start)
	install_spans()
	counters.MeasureFftSnapshots(station)
	var weather := station.get_node("Weather")
	counters.BeginPeak(station)
	weather.ReplayPreview(THUNDERSHOWER)
	weather.SetWindOverride(WIND_FROM_DEGREES, MAX_WIND_M_S)
	weather.SetRainOverride(HALF_RAIN_MM_H)
	var start := Time.get_ticks_msec()
	while Time.get_ticks_msec() - start < SETTLE_MS:
		await RenderingServer.frame_post_draw
	if not place_on_collision_floor(): return
	await draw_frames(12)
	print("GROUND_CONTACT_STATE pos=", player.global_position, " physics=", player.is_physics_processing(), " floor=", player.is_on_floor())
	if not await wait_for_floor(): return
	header.insert(FIELDS.size(), "engine_process_monitor_ms")
	for i in FFT_COLUMNS.size():
		header.insert(FIELDS.size() + i + 1, FFT_COLUMNS[i])
	var air: Vector4 = counters.PeakSample()
	var atlas: Texture2D = water.get_shader_parameter("fft_sea_field")
	if not atlas is Texture2DRD:
		fail("The audit requires the incremental RenderingDevice atlas.")
		return
	print("GROUND_STORM_START wind=", air.x, " rain=", air.y, " eye=", eye.global_position, " floor=", player.is_on_floor())
	if absf(air.x - MAX_WIND_M_S) > 0.05 or absf(air.y - HALF_RAIN_MM_H) > 0.05:
		fail("The storm did not reach the requested wind and rain.")
		return
	if not await measure_case(): return
	print("GROUND_STORM_COMPLETE off_floor=", off_floor_frames, " frames=", records.size(),
		" eye=", eye.global_position, " maximum_yard_offset_m=", max_yard_offset_m)
	counters.EndPeak()
	await release_patrol()
	quit()

func begin_capture() -> bool:
	if not player.is_physics_processing() or not player.is_on_floor():
		return fail("The storm audit requires an actively grounded player.")
	counters.TakeFftSnapshotMetrics()
	for span: Interval in spans.values(): span.elapsed_usec = 0
	start_totals = totals()
	capture_eye = eye.global_position
	capture_started_unix_ms = int(Time.get_unix_time_from_system() * MS_PER_SECOND)
	return true

func frame_fields(i: int, wall: float, drawn_usec: int) -> PackedFloat64Array:
	if wall > 0:
		if not player.is_on_floor(): off_floor_frames += 1
		var position := player.global_position
		var offset := Vector2(position.x - authored_stance.x, position.z - authored_stance.z)
		max_yard_offset_m = maxf(max_yard_offset_m, offset.length())
	var values := super.frame_fields(i, wall, drawn_usec)
	values.append(Performance.get_monitor(Performance.TIME_PROCESS) * US_PER_MS)
	values.append_array(counters.TakeFftSnapshotMetrics())
	return values

func validate_capture() -> bool:
	if off_floor_frames > 0: return fail("The player lost ground during the measured frames.")
	if max_yard_offset_m > MAX_YARD_OFFSET_M: return fail("The player left the WATCH summit path measurement area.")
	return super.validate_capture()
