extends SceneTree

const SIZE := Vector2i(2560, 1440)
const STEP := 1.0 / 60.0
var target := SubViewport.new()
var lens: CanvasLayer
var target_id: String
var history_ids: Array[String] = []
var mutex := Mutex.new()
var times: Array[float] = []
var film_times: Array[float] = []
var first_wet_ms := 0.0
var last_gpu_frame := -1
var consumed := 0

func _initialize() -> void:
	call_deferred("run")

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		push_error("Lens timing requires a graphics device.")
		quit(1)
		return
	target.size = SIZE
	target.disable_3d = true
	target.use_hdr_2d = true
	target.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(target)
	var plate := TextureRect.new()
	plate.texture = load("res://icon.svg")
	plate.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	plate.size = SIZE
	target.add_child(plate)
	var station_water = load("res://world/weather/submersion/submersion.tscn").instantiate()
	lens = station_water.get_node("WetLens")
	station_water.remove_child(lens)
	station_water.free()
	lens.process_mode = Node.PROCESS_MODE_DISABLED
	target.add_child(lens)
	RenderingServer.viewport_set_measure_render_time(target.get_viewport_rid(), true)
	target_id = str(target.get_viewport_rid().get_id())
	for child in lens.get_children():
		if child is SubViewport:
			history_ids.append(str(child.get_viewport_rid().get_id()))
			RenderingServer.viewport_set_measure_render_time(child.get_viewport_rid(), true)
	print("Lens GPU ", RenderingServer.get_video_adapter_name(), " HDR target ", target.size)
	await RenderingServer.frame_post_draw
	await process_frame
	var passed := await sample("dry", false)
	if passed: passed = await first_exit()
	if passed: passed = await sample("full exit", true)
	if passed: passed = await sample("dry again", false)
	target.queue_free()
	await target.tree_exited
	quit(0 if passed else 1)

func sample(label: String, wet: bool) -> bool:
	lens.ClearFilm()
	times.clear()
	film_times.clear()
	consumed = 0
	for i in 192:
		var entry := wet and i % 48 == 0
		lens.SetWaterline(Vector4.ONE if entry else -Vector4.ONE, STEP)
		if not wet and lens.visible:
			push_error("A dry lens submitted a composite.")
			return false
		await RenderingServer.frame_post_draw
		if i >= 48: RenderingServer.call_on_render_thread(capture)
	await finish_captures(144)
	times.sort()
	film_times.sort()
	if times.size() < 140 or (wet and film_times.size() < 140) or (not wet and not film_times.is_empty()):
		push_error("Missing or unexpected GPU viewport markers for %s (main %d, film %d)." % [label, times.size(), film_times.size()])
		return false
	var history_median := 0.0 if film_times.is_empty() else film_times[film_times.size() / 2]
	print("%s GPU total median/P95 %.3f / %.3f ms, history median %.3f ms, history draws %d" %
			[label, times[times.size() / 2], times[floori(0.95 * (times.size() - 1))], history_median, film_times.size()])
	return true

func first_exit() -> bool:
	lens.ClearFilm()
	lens.SetWaterline(Vector4.ONE, 0)
	await RenderingServer.frame_post_draw
	consumed = 0
	first_wet_ms = 0
	lens.SetWaterline(-Vector4.ONE, STEP)
	for i in 24:
		await RenderingServer.frame_post_draw
		RenderingServer.call_on_render_thread(capture)
	await finish_captures(24)
	print("First exit GPU total %.3f ms" % first_wet_ms)
	return first_wet_ms > 0

func finish_captures(count: int) -> void:
	while true:
		mutex.lock()
		var done := consumed >= count
		mutex.unlock()
		if done: return
		await process_frame

func capture() -> void:
	var rd := RenderingServer.get_rendering_device()
	var frame := rd.get_captured_timestamps_frame()
	mutex.lock()
	if frame != last_gpu_frame:
		var starts := {}
		var main_ms := 0.0
		var film_ms := 0.0
		for i in rd.get_captured_timestamps_count():
			var tag := rd.get_captured_timestamp_name(i)
			if not tag.begins_with("vp_"): continue
			var id := tag.get_slice("_", 2)
			if id != target_id and not history_ids.has(id): continue
			var ns := rd.get_captured_timestamp_gpu_time(i)
			if tag.begins_with("vp_begin_"): starts[id] = ns
			elif tag.begins_with("vp_end_") and starts.has(id):
				var ms := (ns - int(starts[id])) / 1000000.0
				if id == target_id: main_ms = ms
				else: film_ms += ms
		if main_ms > 0: times.append(main_ms + film_ms)
		if film_ms > 0:
			film_times.append(film_ms)
			if first_wet_ms <= 0: first_wet_ms = main_ms + film_ms
		last_gpu_frame = frame
	consumed += 1
	mutex.unlock()
