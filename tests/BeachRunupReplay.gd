extends "res://tests/BeachBreakerPatrol.gd"

const SAND_WASH := "vec2 wash = active_beach_wash(sand * connected, column, pixel_m);"
const SAMPLE_INTERVAL := 8
const MIN_LANDING_SHARE := 0.002
const RETREAT_FRACTION := 0.20
var active_shore: Shader
var bare_shore := Shader.new()
var peak_wash := 0.0
var retreated := false

func run() -> void:
	if not configure() or not select_view(): return
	if run_kind != Run.REPLAY or replay_sea != ReplaySea.BREEZE or shore_view not in [ShoreView.PROFILE, ShoreView.BERTH_OBLIQUE]:
		fail("Run the small-wave regression with --mode=replay --sea=breeze --view=berth-oblique or --view=profile.")
		return
	if RenderingServer.get_rendering_device() == null:
		fail("Small-wave runup requires a rendered shore.")
		return
	if not set_beach_view(): return
	active_shore = sand_material().shader
	if not active_shore.code.contains(SAND_WASH):
		fail("Could not isolate the active runup on sand.")
		return
	bare_shore.code = active_shore.code.replace(SAND_WASH, "vec2 wash = vec2(0.0);")
	await draw_frames(warmup_frames)
	if not await measure_runup(): return
	await release_beach_scene()
	active_shore = null
	bare_shore = null
	await draw_frames(12)
	print("Peak repeatable sand wash %.3f%%, retreat %s" % [100.0 * peak_wash, retreated])
	if not retreated: fail("The sand did not show a visible landing followed by retreat.")
	else: quit()

func measure_runup() -> bool:
	var report := FileAccess.open(output.path_join("shore.csv"), FileAccess.WRITE)
	if report == null: return fail("Could not write the runup measurements.")
	report.store_line("frame,wave_clock,changed_share")
	for frame in shot_frames:
		await RenderingServer.frame_post_draw
		if frame % SAMPLE_INTERVAL != 0: continue
		var wave_time: float = water.get_shader_parameter("wave_clock")
		var rate := Engine.time_scale
		paused = true
		Engine.time_scale = 0.0
		eye.fov = PROFILE_FOV_DEG
		var ok := await sample_shore(frame, wave_time, report)
		Engine.time_scale = rate
		paused = false
		if not ok: return false
	report.close()
	return true

func sample_shore(frame: int, wave_time: float, report: FileAccess) -> bool:
	var states: Array[Shader] = [active_shore, bare_shore, active_shore]
	var shots: Array[Image] = []
	for i in states.size():
		if not select_sand_shader(states[i]): return false
		await draw_frames(3)
		if root.get_camera_3d() != eye or not eye.global_transform.is_equal_approx(beach_pose):
			return fail("The shore camera moved during the frozen comparison.")
		var path := output.path_join("%04d-%d.png" % [frame, i])
		if sdr.WritePng(root, path) != OK: return fail("Could not capture " + path)
		shots.append(Image.load_from_file(path))
	if wave_time != water.get_shader_parameter("wave_clock"): return fail("The wave advanced within a frozen sample.")
	var share := changed_share(shots[0], shots[1], shots[2])
	peak_wash = maxf(peak_wash, share)
	retreated = retreated or (peak_wash >= MIN_LANDING_SHARE and share < peak_wash * RETREAT_FRACTION)
	report.store_csv_line([frame, wave_time, share])
	return true
