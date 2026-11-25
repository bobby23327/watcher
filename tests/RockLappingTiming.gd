extends "res://tests/RockLappingReplay.gd"

const BLOCK_ORDER := [false, true, true, false, true, false, false, true]
const SETTLE := 24
const SIMULATION_HZ := 60.0
var histories := {}
var stamps := {}
var stamp_lock := Mutex.new()
var last_gpu_frame := -1
var rock_materials: Array[ShaderMaterial] = []
var measure_sea := true
var measure_rock := true
var chart: Vector4
var clock_start: float

func record_cliff() -> bool:
	var transport := station.get_node("Weather/Sea/FoamTransport")
	if not prepare_timing(transport): return false
	var rows := []
	for enabled: bool in BLOCK_ORDER:
		water.set_shader_parameter("rock_chart", chart if enabled and measure_sea else Vector4.ZERO)
		var row := await measure_block(transport, enabled)
		if row.is_empty(): return false
		row["enabled"] = enabled
		rows.append(row)
	var report := FileAccess.open(output + "/paired-gpu.json", FileAccess.WRITE)
	if report == null: return fail("Could not write basalt timing blocks.")
	report.store_string(JSON.stringify(rows))
	return true

func prepare_timing(transport: Node) -> bool:
	for buffer in transport.get_children():
		if buffer is SubViewport:
			RenderingServer.viewport_set_measure_render_time(buffer.get_viewport_rid(), true)
			histories[str(buffer.get_viewport_rid().get_id())] = true
	if histories.size() != 2: return fail("Expected both production foam history targets.")
	chart = water.get_shader_parameter("rock_chart")
	if chart.z <= 0.0: return fail("Missing basalt chart.")
	measure_sea = "--component=rock" not in OS.get_cmdline_user_args()
	measure_rock = "--component=sea" not in OS.get_cmdline_user_args()
	for rock in station.get_tree().get_nodes_in_group("detail_basalt"):
		if station.is_ancestor_of(rock): rock_materials.append(rock.material_override)
	clock_start = water.get_shader_parameter("wave_clock")
	station.process_mode = Node.PROCESS_MODE_DISABLED
	return true

func measure_block(transport: Node, enabled: bool) -> Dictionary:
	var viewport_ms := PackedFloat64Array()
	stamp_lock.lock()
	stamps.clear()
	stamp_lock.unlock()
	for i in range(SETTLE + shot_frames):
		var clock_s := clock_start + i / SIMULATION_HZ
		water.set_shader_parameter("wave_clock", clock_s)
		transport.UpdateTransport(1.0 / SIMULATION_HZ, clock_s, Vector2.ZERO, water, 1.0)
		for rock in rock_materials:
			rock.set_shader_parameter("rock_chart", chart if enabled and measure_rock else Vector4.ZERO)
		await RenderingServer.frame_post_draw
		if i >= SETTLE:
			viewport_ms.append(RenderingServer.viewport_get_measured_render_time_gpu(view.get_viewport_rid()))
			RenderingServer.call_on_render_thread(read_history_stamps)
	await draw_frames(3)
	stamp_lock.lock()
	var history_ms := PackedFloat64Array(stamps.values())
	stamp_lock.unlock()
	if viewport_ms.has(0.0) or history_ms.size() < shot_frames * 0.32 or history_ms.has(0.0):
		fail("Incomplete main or foam viewport GPU timestamps.")
		return {}
	print("Cliff and history GPU P50 ms ", percentile(viewport_ms, 0.5), " / ", percentile(history_ms, 0.5))
	return {"cliff_ms": Array(viewport_ms), "history_ms": Array(history_ms)}

func read_history_stamps() -> void:
	var device := RenderingServer.get_rendering_device()
	var frame := device.get_captured_timestamps_frame()
	stamp_lock.lock()
	if frame != last_gpu_frame:
		var begins := {}
		for i in device.get_captured_timestamps_count():
			var tag := device.get_captured_timestamp_name(i)
			if not tag.begins_with("vp_"): continue
			var id := tag.get_slice("_", 2)
			if not histories.has(id): continue
			var ns := device.get_captured_timestamp_gpu_time(i)
			if tag.begins_with("vp_begin_"): begins[id] = ns
			elif tag.begins_with("vp_end_") and begins.has(id):
				stamps[frame] = (ns - float(begins[id])) / 1000000.0
		last_gpu_frame = frame
	stamp_lock.unlock()
