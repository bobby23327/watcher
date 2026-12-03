extends "res://tests/PatrolFrameAudit.gd"

const PROBE := preload("res://tests/PatrolSpikeProbe.cs")
const TRIGGER_OPTION := "--spike-ms="
const REQUIRE_ETW_OPTION := "--require-etw=true"
const ZERO_GC_OPTION := "--spike-require-zero-gc=true"
const REFERENCE_BREEZE_SHORE := Vector2(BEACH_X, 28.36517)
const REFERENCE_EYE := Vector3(-10.072065, 3.321434, 26.615171)
const EYE_TOLERANCE_M := 0.02
const DEFAULT_TRIGGER_MS := 50.0
const THREE_FRAME_BUDGET_MS := 33.33
const SEVERE_FRAME_MS := 100.0
const PRE_TRIGGER_FRAMES := 16
const POST_TRIGGER_FRAMES := 8
const HISTORY_CAPACITY := PRE_TRIGGER_FRAMES + 1
const CALLBACK_FIELDS := ["weather_us", "ocean_us", "player_process_us"]
const SCENE_GC_FIELD := "scene_gc_pause_us"
const EXTRA_FIELDS := ["godot_frame", "scene_begin_qpc", "scene_end_qpc", "scene_thread_cpu_us",
	SCENE_GC_FIELD, "frame_gc_pause_us", "draw_finished_qpc"]

class TracedEdge extends Edge:
	var probe: RefCounted

	func stamp() -> void:
		if opening: probe.BeginScene()
		super.stamp()
		if not opening: probe.EndScene()

var probe := PROBE.new()
var history: Array[PackedFloat64Array] = []
var walls := PackedFloat64Array()
var scene_column: int
var gpu_column: int
var scene_gc_column: int
var callback_columns := PackedInt32Array()
var previous_pause_us: int
var peak_frame := -1
var peak_uncovered_ms := -1.0
var max_uncovered_ms := 0.0
var peak_scene_ms := 0.0
var peak_wall_frame := -1
var peak_wall_ms := 0.0
var walls_over_budget := 0
var walls_50ms := 0
var walls_100ms := 0
var uncovered_50ms := 0
var uncovered_100ms := 0
var sampled_frames := 0
var trigger_ms := DEFAULT_TRIGGER_MS
var require_etw := false
var require_zero_gc := false
var main_thread_id: int

func choose_case() -> bool:
	if not super.choose_case(): return false
	if OS.get_name() != "Windows" or scenario != LoadCase.BREEZE or counters.UsesFixedFrameClock():
		return fail("The spike audit requires Windows and a real-clock breeze replay.")
	for arg in OS.get_cmdline_user_args():
		if arg == REQUIRE_ETW_OPTION: require_etw = true
		if arg == ZERO_GC_OPTION: require_zero_gc = true
		if not arg.begins_with(TRIGGER_OPTION): continue
		var number := arg.trim_prefix(TRIGGER_OPTION)
		if not number.is_valid_float(): return fail("The spike trigger must be a finite time in ms.")
		trigger_ms = number.to_float()
		if not is_finite(trigger_ms) or trigger_ms <= 0.0:
			return fail("The spike trigger must be positive and finite.")
	return true

func place_beach_camera(_shore: Vector2) -> void:
	# The waterline moves during real-clock warmup. Anchor the stance to the original capture instead.
	super.place_beach_camera(REFERENCE_BREEZE_SHORE)

func bound_scene_tick(physics: bool) -> void:
	if physics:
		super.bound_scene_tick(true)
		return
	var span := Interval.new()
	spans["scene_process_us"] = span
	var begin := TracedEdge.new()
	var end := TracedEdge.new()
	begin.probe = probe
	end.probe = probe
	make_edge(span, true, false, -EDGE_PRIORITY, root, begin)
	make_edge(span, false, false, EDGE_PRIORITY, root, end)

func measure_case() -> bool:
	if not prepare_spike_capture(): return false
	await RenderingServer.frame_post_draw
	if not begin_capture(): return false
	if not check_reference_eye(): return false
	previous_pause_us = probe.GcPauseUs()
	var previous := Time.get_ticks_usec()
	for i in shot_frames:
		probe.Arm(i)
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_usec()
		var draw_qpc: int = probe.RelativeQpc()
		if not player.is_physics_processing() or not probe.FrameComplete():
			return fail("Incomplete scene process markers or disabled player at frame %d." % i)
		if not sample_spike_frame(i, (now - previous) / US_PER_MS, now, draw_qpc): return false
		previous = now
		if peak_uncovered_ms >= trigger_ms and i >= peak_frame + POST_TRIGGER_FRAMES: break
	capture_finished_unix_ms = int(Time.get_unix_time_from_system() * MS_PER_SECOND)
	var end_totals := totals()
	if records.is_empty(): return fail("No scene frame matched the GC filter.")
	if not validate_capture() or not check_native_target() or not check_reference_eye(): return false
	return write_capture(end_totals)

func check_reference_eye() -> bool:
	return eye.global_position.distance_to(REFERENCE_EYE) <= EYE_TOLERANCE_M or fail("The breeze replay left its reference stance.")

func prepare_spike_capture() -> bool:
	var etw_active: bool = probe.EtwEnabled()
	if require_etw and not etw_active: return fail("Start an ETW session for Watcher-PatrolFrames before the replay.")
	if trial_id.is_empty(): trial_id = "patrol-spike-%d" % OS.get_process_id()
	main_thread_id = probe.MainThreadId()
	history.resize(HISTORY_CAPACITY)
	walls.resize(shot_frames)
	scene_column = header.find("scene_process_us")
	gpu_column = header.find("root_gpu_ms")
	for field: String in CALLBACK_FIELDS: callback_columns.append(header.find(field))
	header.append_array(PackedStringArray(EXTRA_FIELDS))
	scene_gc_column = header.find(SCENE_GC_FIELD)
	return true

func sample_spike_frame(i: int, wall: float, now: int, draw_qpc: int) -> bool:
	var row := sample_frame(i, wall, now)
	if wall <= 0.0 or row[gpu_column] <= 0.0: return fail("Missing wall or GPU timing at frame %d." % i)
	row.append_array(probe.TakeScene())
	var pause_us: int = probe.GcPauseUs()
	row.append(pause_us - previous_pause_us)
	row.append(draw_qpc)
	previous_pause_us = pause_us
	var untracked_us := row[scene_column]
	for column in callback_columns: untracked_us -= row[column]
	var uncovered_ms := untracked_us / US_PER_MS
	accumulate_frame(i, wall, row[scene_column] / US_PER_MS, uncovered_ms)
	keep_context(i, row, uncovered_ms)
	return true

func accumulate_frame(i: int, wall: float, scene_ms: float, uncovered_ms: float) -> void:
	walls[i] = wall
	sampled_frames += 1
	if wall > peak_wall_ms:
		peak_wall_ms = wall
		peak_wall_frame = i
	peak_scene_ms = maxf(peak_scene_ms, scene_ms)
	max_uncovered_ms = maxf(max_uncovered_ms, uncovered_ms)
	if wall > THREE_FRAME_BUDGET_MS: walls_over_budget += 1
	if wall >= DEFAULT_TRIGGER_MS: walls_50ms += 1
	if wall >= SEVERE_FRAME_MS: walls_100ms += 1
	if uncovered_ms >= DEFAULT_TRIGGER_MS: uncovered_50ms += 1
	if uncovered_ms >= SEVERE_FRAME_MS: uncovered_100ms += 1

func keep_context(i: int, row: PackedFloat64Array, uncovered_ms: float) -> void:
	history[i % HISTORY_CAPACITY] = row
	var eligible := not require_zero_gc or row[scene_gc_column] == 0.0
	if eligible and (peak_frame < 0 or uncovered_ms > peak_uncovered_ms):
		peak_frame = i
		peak_uncovered_ms = uncovered_ms
		records.clear()
		for frame in range(maxi(0, i - PRE_TRIGGER_FRAMES), i + 1):
			records.append(history[frame % HISTORY_CAPACITY])
	elif peak_frame >= 0 and i <= peak_frame + POST_TRIGGER_FRAMES:
		records.append(row)

func capture_host_evidence() -> Dictionary:
	var evidence := super.capture_host_evidence()
	var samples := walls.slice(0, sampled_frames)
	evidence.spike = {"main_thread_id": main_thread_id, "etw_enabled": probe.EtwEnabled(),
		"qpc_origin": probe.QpcOrigin(), "qpc_frequency": probe.QpcFrequency(),
		"require_zero_scene_gc_pause": require_zero_gc, "max_uncovered_ms": max_uncovered_ms,
		"trigger_ms": trigger_ms, "triggered": peak_uncovered_ms >= trigger_ms,
		"requested_frames": shot_frames, "sampled_frames": sampled_frames, "peak_frame": peak_frame,
		"peak_uncovered_ms": peak_uncovered_ms, "peak_scene_ms": peak_scene_ms,
		"peak_wall_frame": peak_wall_frame, "peak_wall_ms": peak_wall_ms,
		"wall_p50_ms": percentile(samples, 0.50), "wall_p95_ms": percentile(samples, 0.95),
		"wall_p99_ms": percentile(samples, 0.99), "walls_over_33_33_ms": walls_over_budget,
		"walls_at_least_50_ms": walls_50ms, "walls_at_least_100_ms": walls_100ms,
		"uncovered_at_least_50_ms": uncovered_50ms, "uncovered_at_least_100_ms": uncovered_100ms,
		"pre_trigger_frames": peak_frame - int(records.front()[0]),
		"post_trigger_frames": int(records.back()[0]) - peak_frame}
	return evidence
