extends "res://tests/wading/wading_comparison.gd"

const TRACE := preload("res://tests/wading/wading_timestamps.gd")
const NORMAL_PROBE := preload("res://tests/wading/wading_normal_probe.gd")
const PROFILE_FRAMES := 480
const SWITCH_FRAMES := 12
const PROFILE_DIR := "res://.godot/wading-profile"
var trace := TRACE.new()
var probe := NORMAL_PROBE.new()
var physics_start := 0
var process_start := 0
var draw_start := 0
var rows: Array[Dictionary] = []
var capture_start: float
var capture_end: float
var frozen_material: ShaderMaterial
var frozen_window: Vector4

func run() -> void:
	if RenderingServer.get_rendering_device() == null or DirAccess.make_dir_recursive_absolute(PROFILE_DIR) != OK:
		fail("Wading profiling needs a rendering device and a writable output directory.")
		return
	var mode := case_name()
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.size = EXTENT
	var lab := LAB.instantiate()
	root.add_child(lab)
	trace.configure_root(root)
	trace.attach(lab.get_node("Camera"), "transparent")
	for i in WARMUP_FRAMES: await RenderingServer.frame_post_draw
	if not await prepare(lab, mode): return
	capture_start = Time.get_unix_time_from_system()
	await collect(lab, mode)
	capture_end = Time.get_unix_time_from_system()
	var rd := RenderingServer.get_rendering_device()
	for i in rd.get_frame_delay() + 8:
		await RenderingServer.frame_post_draw
		trace.poll()
	if not save(lab, mode): return
	if mode in ["unit", "repeat"] and not await validate_probe(): return
	if mode in ["unit", "repeat"]: probe.release()
	await release_lab(lab)
	quit()

func case_name() -> String:
	var args := OS.get_cmdline_user_args()
	if "--normal-unit" in args: return "unit"
	if "--repeat-normal" in args: return "repeat"
	if "--double-step" in args: return "double"
	if "--switch-a" in args: return "switchA"
	if "--switch-b" in args: return "switchB"
	if "--frozen-face" in args: return "frozen"
	if "--swe-off" in args: return "off"
	if "--solve-only" in args: return "solve"
	if "--normal-only" in args: return "normal"
	return "full"

func prepare(lab: Node, mode: String) -> bool:
	if mode in ["unit", "repeat"]:
		if not probe.setup(lab, root, trace): return fail("Cannot bind the frozen ocean geometry and active height texture.")
		for i in 48:
			probe.select(i)
			await RenderingServer.frame_post_draw
	elif mode == "frozen":
		lab.process_mode = Node.PROCESS_MODE_DISABLED
		frozen_material = lab.get_node("Station/Weather/Sea").material_override
		frozen_window = frozen_material.get_shader_parameter(SWE_WINDOW)
		if frozen_window.z <= 0: return fail("No active frozen window for the transparent-pass replay.")
	else:
		lab.StartProfiling(mode == "normal")
	physics_frame.connect(func(): physics_start = Time.get_ticks_usec())
	process_frame.connect(func(): process_start = Time.get_ticks_usec())
	RenderingServer.frame_pre_draw.connect(func(): draw_start = Time.get_ticks_usec())
	return true

func collect(lab: Node, mode: String) -> void:
	var previous := Time.get_ticks_usec()
	var wet: int = lab.SourceTicks
	var steps: int = lab.SolveCount
	var gc: int = lab.Gen0Collections
	var pause_us: float = lab.ManagedPauseUs
	for token in PROFILE_FRAMES:
		await process_frame
		trace.mark(token)
		var phase := select_phase(lab, token, mode)
		await RenderingServer.frame_post_draw
		var now := Time.get_ticks_usec()
		rows.append({"token":token, "phase":phase, "wet":lab.SourceTicks - wet, "steps":lab.SolveCount - steps,
			"wall_us":now - previous, "before_physics_us":physics_start - previous, "physics_us":process_start - physics_start,
			"process_us":draw_start - process_start, "draw_us":now - draw_start,
			"ripple_cpu_us":lab.RippleCpuUs if lab.is_processing() else 0.0,
			"gen0":lab.Gen0Collections - gc, "pause_us":lab.ManagedPauseUs - pause_us, "depth":lab.PlayerDepth})
		previous = now
		steps = lab.SolveCount
		wet = lab.SourceTicks
		gc = lab.Gen0Collections
		pause_us = lab.ManagedPauseUs
		trace.poll()

func select_phase(lab: Node, token: int, mode: String) -> int:
	if mode in ["unit", "repeat"]: return probe.select(token)
	if mode in ["switchA", "switchB"]:
		var active := (int(token / float(SWITCH_FRAMES)) % 2 == 0) == (mode == "switchA")
		if token % SWITCH_FRAMES == 0:
			lab.set_process(active)
			if not active: lab.get_node("Station/Weather/Sea").material_override.set_shader_parameter(SWE_WINDOW, Vector4.ZERO)
		return int(active)
	if mode != "frozen": return -1
	# AB, BA and AA are adjacent, with the first draw of each block excluded in analysis.
	var phase := floori(float(token) / NORMAL_PROBE.PHASE_FRAMES) % 6
	frozen_material.set_shader_parameter(SWE_WINDOW, frozen_window if phase in [1, 2] else Vector4.ZERO)
	return phase

func save(lab: Node, mode: String) -> bool:
	var stamps := trace.snapshot()
	if stamps.size() != rows.size(): return fail("Incomplete GPU capture: %d/%d" % [stamps.size(), rows.size()])
	for row in rows:
		var stamp: Dictionary = stamps[row.token]
		if not check_marks(stamp, mode, row.steps): return false
		row.merge(stamp)
	var file := FileAccess.open(PROFILE_DIR + "/" + mode + ".json", FileAccess.WRITE)
	if file == null: return fail("Cannot write GPU profile.")
	var pose: Vector3 = lab.ViewPosition
	file.store_string(JSON.stringify({"mode":mode, "camera":[pose.x,pose.y,pose.z], "extent":[root.size.x,root.size.y],
		"msaa":root.msaa_3d, "frames":rows, "device":RenderingServer.get_video_adapter_name(),
		"start_unix":capture_start, "end_unix":capture_end, "process_id":OS.get_process_id()}))
	file.close()
	print("Wading profile ", mode, " frames=", rows.size(), " camera=", pose)
	return true

func check_marks(stamp: Dictionary, mode: String, steps: int) -> bool:
	var pairs := ["root", "transparent"]
	if steps > 0: pairs.append("solve")
	elif stamp.has("solve.begin"): return fail("Unexpected solver stamp in control.")
	if mode in ["unit", "repeat"]: pairs.append_array(["left", "right"])
	if stamp.has("duplicate"): return fail("Duplicate render stamp: " + str(stamp))
	for label in pairs:
		var begin: Array = stamp.get(label + ".begin", [])
		var end: Array = stamp.get(label + ".end", [])
		if begin.is_empty() or end.is_empty() or end[1] <= begin[1]:
			return fail("Missing GPU interval %s: %s" % [label, stamp])
	return true

func validate_probe() -> bool:
	probe.select(0)
	for i in 4: await RenderingServer.frame_post_draw
	var active := probe.different_pixels()
	probe.select(16)
	for i in 4: await RenderingServer.frame_post_draw
	var control := probe.different_pixels()
	print("Normal isolated raster changed samples=", active, " repeated control=", control)
	return active > control or fail("Normal draw produced no distinguishable pixels.")
