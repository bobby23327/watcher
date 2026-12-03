class_name PatrolSpikeAuditLoop
extends "res://tests/PatrolFrameAudit.gd"

enum Trigger { SCENE, GC, OUTSIDE, WALL, OBSERVE }

const PROBE := preload("res://tests/PatrolSpikeProbe.cs")
const CALLBACKS := preload("res://tests/PatrolCallbackAudit.gd")
const OPTIONS := {"scene": Trigger.SCENE, "gc": Trigger.GC,
	"outside": Trigger.OUTSIDE, "wall": Trigger.WALL, "observe": Trigger.OBSERVE}
const TRIGGER_DEFAULTS := {Trigger.SCENE: 25.0, Trigger.GC: 10.0, Trigger.OUTSIDE: 40.0, Trigger.WALL: 100.0}
const REFERENCE_BREEZE_SHORE := Vector2(BEACH_X, 28.36517)
const REFERENCE_EYE := Vector3(-10.072065, 3.321434, 26.615171)
const EYE_TOLERANCE_M := 0.02
const THREE_FRAME_BUDGET_MS := 33.33
const LONG_FRAME_MS := 50.0
const SEVERE_FRAME_MS := 100.0
const PRE_TRIGGER_FRAMES := 16
const POST_TRIGGER_FRAMES := 8
const HISTORY_CAPACITY := PRE_TRIGGER_FRAMES + 1
const CALLBACK_FIELDS := ["weather_us", "ocean_us", "player_process_us"]
const SCENE_GC_FIELD := "scene_gc_pause_us"
const FRAME_GC_FIELD := "frame_gc_pause_us"
const EXTRA_FIELDS := ["godot_frame", "scene_begin_qpc", "scene_end_qpc", "scene_thread_cpu_us",
	SCENE_GC_FIELD, FRAME_GC_FIELD, "draw_finished_qpc", "physics_begin_qpc", "physics_end_qpc", "physics_busy_qpc",
	"draw_begin_qpc", "first_window_input_qpc", "last_window_input_qpc", "window_input_events",
	"previous_draw_qpc", "physics_steps", "window_focused", "process_allocated_delta", "error_count", "previous_audit_us"]

class TracedEdge extends Edge:
	var probe: RefCounted
	var physics: bool

	func stamp() -> void:
		if opening:
			if physics: probe.BeginPhysics()
			else: probe.BeginScene()
		super.stamp()
		if not opening:
			if physics: probe.EndPhysics()
			else: probe.EndScene()

var probe := PROBE.new()
var detailed_callbacks := CALLBACKS.new()
var history: Array[PackedFloat64Array] = []
var walls := PackedFloat64Array()
var scene_column: int
var gpu_column: int
var frame_gc_column: int
var callback_columns := PackedInt32Array()
var previous_pause_us: int
var previous_allocated: int
var previous_errors: int
var previous_physics: int
var previous_draw_qpc: int
var previous_audit_us := 0
var peak_frame := -1
var peak_metric_ms := -1.0
var peak_uncovered_ms := -1.0
var trigger_frame := -1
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
var focused_frames := 0
var multistep_frames := 0
var trigger := Trigger.SCENE
var trigger_ms := float(TRIGGER_DEFAULTS[Trigger.SCENE])
var require_etw := false
var require_zero_gc := false
var observe_callbacks := false
var performance_cores := false
var affinity_mask := 0
var requested_physics_steps := 0
var trace_session := ""
var trace_stopped := false
var etw_started := false
var main_thread_id: int

func choose_case() -> bool:
	if not super.choose_case(): return false
	if OS.get_name() != "Windows" or scenario != LoadCase.BREEZE or counters.UsesFixedFrameClock():
		return fail("The spike audit requires Windows and a real-clock breeze replay.")
	var options := {}
	for arg in OS.get_cmdline_user_args(): options[arg.get_slice("=", 0)] = arg.get_slice("=", 1)
	var mode: String = options.get("--spike-trigger", "scene")
	if not OPTIONS.has(mode): return fail("Unknown patrol spike trigger: " + mode)
	trigger = OPTIONS[mode]
	var threshold: String = options.get("--spike-ms", str(TRIGGER_DEFAULTS.get(trigger, 0.0)))
	if not threshold.is_valid_float(): return fail("The spike trigger must be a finite time in ms.")
	trigger_ms = threshold.to_float()
	if not is_finite(trigger_ms) or (trigger != Trigger.OBSERVE and trigger_ms <= 0.0):
		return fail("The spike trigger must be positive and finite.")
	require_etw = options.get("--require-etw") == "true"
	require_zero_gc = trigger == Trigger.SCENE or options.get("--spike-require-zero-gc") == "true"
	observe_callbacks = options.get("--spike-callbacks") == "true"
	performance_cores = options.get("--spike-performance-cores") == "true"
	trace_session = options.get("--spike-trace-session", "")
	return apply_controls(options.get("--spike-physics-steps", "0"))

func apply_controls(step_limit: String) -> bool:
	if not step_limit.is_valid_int() or step_limit.to_int() < 0:
		return fail("The diagnostic step limit must be a non-negative integer.")
	requested_physics_steps = step_limit.to_int()
	if requested_physics_steps > 0: Engine.max_physics_steps_per_frame = requested_physics_steps
	if performance_cores:
		affinity_mask = probe.UsePerformanceCores()
		if affinity_mask == 0: return fail("The diagnostic could not select performance cores.")
	return true

func place_beach_camera(_shore: Vector2) -> void:
	# The waterline moves during real-clock warmup. Anchor the stance to the original capture instead.
	super.place_beach_camera(REFERENCE_BREEZE_SHORE)

func bound_scene_tick(physics: bool) -> void:
	var span := Interval.new()
	spans["scene_physics_us" if physics else "scene_process_us"] = span
	for opening in [true, false]:
		var edge := TracedEdge.new()
		edge.physics = physics
		edge.probe = probe
		make_edge(span, opening, physics, -EDGE_PRIORITY if opening else EDGE_PRIORITY, root, edge)

func mark_render_start() -> void:
	super.mark_render_start()
	probe.BeginDraw()

func observe_input(_event: InputEvent) -> void:
	probe.ObserveInput()

func collect_process_nodes(node: Node, results: Array[Node]) -> void:
	if node is Edge: return
	if node.is_processing(): results.append(node)
	for child in node.get_children(): collect_process_nodes(child, results)

func measure_case() -> bool:
	if not prepare_spike_capture(): return false
	await RenderingServer.frame_post_draw
	if not begin_capture() or not check_reference_eye(): return false
	prime_counters()
	var measured := await capture_frames()
	capture_finished_unix_ms = int(Time.get_unix_time_from_system() * MS_PER_SECOND)
	probe.StopErrorCounter()
	if not stop_trace() or not measured: return false
	if records.is_empty(): return fail("No frame matched the spike filter.")
	if not validate_capture() or not check_native_target() or not check_reference_eye(): return false
	return write_capture(totals())

func prime_counters() -> void:
	probe.StartErrorCounter()
	previous_pause_us = probe.GcPauseUs()
	previous_allocated = counters.ProcessBytes(false)
	previous_errors = probe.ErrorCount()
	previous_physics = Engine.get_physics_frames()
	previous_draw_qpc = probe.MarkDrawEnd(-1)

func capture_frames() -> bool:
	for i in shot_frames + POST_TRIGGER_FRAMES:
		probe.Arm(i)
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_usec()
		var draw_qpc: int = probe.MarkDrawEnd(i)
		if not player.is_physics_processing() or not probe.FrameComplete():
			return fail("Incomplete scene process markers or disabled player at frame %d." % i)
		var wall := (draw_qpc - previous_draw_qpc) * MS_PER_SECOND / probe.QpcFrequency()
		if not sample_spike_frame(i, wall, now, draw_qpc): return false
		previous_draw_qpc = draw_qpc
		previous_audit_us = Time.get_ticks_usec() - now
		if trigger_frame >= 0:
			if i == trigger_frame + POST_TRIGGER_FRAMES: return true
		elif i + 1 == shot_frames:
			return true
	return fail("The spike audit did not reach its capture limit.")

func stop_trace() -> bool:
	if trace_session.is_empty(): return true
	var trace_log := []
	var wpr := OS.get_environment("SystemRoot").path_join("System32/wpr.exe")
	var args := PackedStringArray(["-stop", output.path_join("patrol.etl"), "Watcher Patrol Breeze",
		"-instancename", trace_session])
	var result := OS.execute(wpr, args, trace_log, true)
	trace_stopped = result == OK
	for line in trace_log: print(line)
	return trace_stopped or fail("WPR stop failed with exit code %d." % result)

func check_reference_eye() -> bool:
	return eye.global_position.distance_to(REFERENCE_EYE) <= EYE_TOLERANCE_M or fail("The breeze replay left its reference stance.")

func prepare_spike_capture() -> bool:
	etw_started = probe.EtwEnabled()
	if require_etw and not etw_started: return fail("Start an ETW session for Watcher-PatrolFrames before the replay.")
	if trial_id.is_empty(): trial_id = "patrol-spike-%d" % OS.get_process_id()
	if not trace_session.is_empty() and (not require_etw or trace_session != trial_id):
		return fail("The trace session must match the audit run ID.")
	main_thread_id = probe.MainThreadId()
	if performance_cores: root.grab_focus()
	root.window_input.connect(observe_input)
	history.resize(HISTORY_CAPACITY)
	walls.resize(shot_frames + POST_TRIGGER_FRAMES)
	scene_column = header.find("scene_process_us")
	gpu_column = header.find("root_gpu_ms")
	for field: String in CALLBACK_FIELDS: callback_columns.append(header.find(field))
	header.append_array(PackedStringArray(EXTRA_FIELDS))
	frame_gc_column = header.find(FRAME_GC_FIELD)
	if observe_callbacks:
		var nodes: Array[Node] = []
		collect_process_nodes(game, nodes)
		detailed_callbacks.install(nodes)
		header.append_array(detailed_callbacks.fields)
	return true

func sample_spike_frame(i: int, wall: float, now: int, draw_qpc: int) -> bool:
	var row := sample_frame(i, wall, now)
	if wall <= 0.0 or row[gpu_column] <= 0.0: return fail("Missing wall or GPU timing at frame %d." % i)
	row.append_array(probe.TakeScene())
	var pause_us: int = probe.GcPauseUs()
	row.append(pause_us - previous_pause_us)
	row.append(draw_qpc)
	row.append_array(probe.TakeEnginePhases())
	row.append_array(collect_frame_context())
	row.append_array(detailed_callbacks.collect(spans["scene_process_us"].start_usec))
	previous_pause_us = pause_us
	var scene_ms := row[scene_column] / US_PER_MS
	var uncovered_us := row[scene_column]
	for column in callback_columns: uncovered_us -= row[column]
	var uncovered_ms := uncovered_us / US_PER_MS
	accumulate_frame(i, wall, scene_ms, uncovered_ms)
	keep_context(i, row, uncovered_ms, trigger_value(wall, scene_ms, uncovered_ms, row[frame_gc_column]))
	return true

func collect_frame_context() -> PackedFloat64Array:
	var physics := Engine.get_physics_frames()
	var steps := physics - previous_physics
	var has_focus := root.has_focus()
	var allocated: int = counters.ProcessBytes(false)
	var errors: int = probe.ErrorCount()
	var context := PackedFloat64Array([previous_draw_qpc, steps, int(has_focus), allocated - previous_allocated,
		errors - previous_errors, previous_audit_us])
	if steps > 1: multistep_frames += 1
	if has_focus: focused_frames += 1
	previous_physics = physics
	previous_allocated = allocated
	previous_errors = errors
	return context

func trigger_value(wall: float, scene_ms: float, uncovered_ms: float, gc_us: float) -> float:
	match trigger:
		Trigger.GC: return gc_us / US_PER_MS
		Trigger.OUTSIDE: return wall - scene_ms
		Trigger.WALL, Trigger.OBSERVE: return wall
	return uncovered_ms

func accumulate_frame(i: int, wall: float, scene_ms: float, uncovered_ms: float) -> void:
	walls[i] = wall
	sampled_frames += 1
	if wall > peak_wall_ms:
		peak_wall_ms = wall
		peak_wall_frame = i
	peak_scene_ms = maxf(peak_scene_ms, scene_ms)
	max_uncovered_ms = maxf(max_uncovered_ms, uncovered_ms)
	if wall > THREE_FRAME_BUDGET_MS: walls_over_budget += 1
	if wall >= LONG_FRAME_MS: walls_50ms += 1
	if wall >= SEVERE_FRAME_MS: walls_100ms += 1
	if uncovered_ms >= LONG_FRAME_MS: uncovered_50ms += 1
	if uncovered_ms >= SEVERE_FRAME_MS: uncovered_100ms += 1

func keep_context(i: int, row: PackedFloat64Array, uncovered_ms: float, metric: float) -> void:
	history[i % HISTORY_CAPACITY] = row
	var eligible := not require_zero_gc or row[frame_gc_column] == 0.0
	if trigger_frame < 0 and eligible and (peak_frame < 0 or metric > peak_metric_ms):
		peak_frame = i
		peak_metric_ms = metric
		peak_uncovered_ms = uncovered_ms
		records.clear()
		for frame in range(maxi(0, i - PRE_TRIGGER_FRAMES), i + 1):
			records.append(history[frame % HISTORY_CAPACITY])
		if trigger != Trigger.OBSERVE and metric >= trigger_ms: trigger_frame = i
	elif peak_frame >= 0 and i <= peak_frame + POST_TRIGGER_FRAMES:
		records.append(row)

func capture_host_evidence() -> Dictionary:
	var evidence := super.capture_host_evidence()
	var samples := walls.slice(0, sampled_frames)
	evidence.spike = {"main_thread_id": main_thread_id, "etw_enabled": etw_started, "trace_stopped": trace_stopped,
		"qpc_origin": probe.QpcOrigin(), "qpc_frequency": probe.QpcFrequency(),
		"require_zero_frame_gc_pause": require_zero_gc, "max_uncovered_ms": max_uncovered_ms,
		"trigger_kind": OPTIONS.find_key(trigger), "trigger_ms": trigger_ms, "triggered": trigger_frame >= 0,
		"requested_frames": shot_frames, "sampled_frames": sampled_frames, "peak_frame": peak_frame,
		"peak_metric_ms": peak_metric_ms, "peak_uncovered_ms": peak_uncovered_ms, "peak_scene_ms": peak_scene_ms,
		"peak_wall_frame": peak_wall_frame, "peak_wall_ms": peak_wall_ms,
		"wall_p50_ms": percentile(samples, 0.50), "wall_p95_ms": percentile(samples, 0.95),
		"wall_p99_ms": percentile(samples, 0.99), "walls_over_33_33_ms": walls_over_budget,
		"walls_at_least_50_ms": walls_50ms, "walls_at_least_100_ms": walls_100ms,
		"uncovered_at_least_50_ms": uncovered_50ms, "uncovered_at_least_100_ms": uncovered_100ms,
		"pre_trigger_frames": peak_frame - int(records.front()[0]),
		"post_trigger_frames": int(records.back()[0]) - peak_frame, "focused_frames": focused_frames,
		"multistep_frames": multistep_frames, "physics_step_limit": Engine.max_physics_steps_per_frame,
		"affinity_mask": affinity_mask, "measured_callbacks": detailed_callbacks.intervals.size(),
		"skipped_subthread_callbacks": detailed_callbacks.skipped_subthread}
	return evidence
