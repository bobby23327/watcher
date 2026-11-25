extends SceneTree

const WARMUP_FRAMES := 480
const SAMPLE_FRAMES := 360
const HISTORY_HZ := 24
const TEST_HZ := 60
const STORM := 1
const NS_PER_MS := 1000000.0

var game: Node3D
var water: ShaderMaterial
var targets: Dictionary[RID, SubViewport] = {}
var samples: Dictionary[RID, Array] = {}
var previous := RID()
var markers: Dictionary[String, RID] = {}
var publications: Dictionary[RID, int] = {}
var captured_frames := 0
var last_gpu_frame := -1
var mutex := Mutex.new()

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	if RenderingServer.get_rendering_device() == null:
		fail("Foam transport timing requires a graphics device.")
		return
	game = load("res://game/main.tscn").instantiate()
	root.add_child(game)
	if not set_up_storm() or not set_up_targets():
		fail("The storm and both foam transport targets are required.")
		return
	for frame in WARMUP_FRAMES:
		await RenderingServer.frame_post_draw
	for frame in SAMPLE_FRAMES:
		await RenderingServer.frame_post_draw
		if not record_publication():
			fail("The published foam target did not render a timed canvas draw.")
			return
	while get_capture_count() < SAMPLE_FRAMES:
		await process_frame
	var passed := report()
	for voice in game.find_children("*", "AudioStreamPlayer3D", true, false): voice.stop()
	for voice in game.find_children("*", "AudioStreamPlayer", true, false): voice.stop()
	game.queue_free()
	await game.tree_exited
	await create_timer(0.3).timeout
	quit(0 if passed else 1)

func set_up_storm() -> bool:
	var station := game.get_node("WatchStation")
	if station.SetWeather(STORM) != OK: return false
	root.mode = Window.MODE_WINDOWED
	root.size = Vector2i(800, 450)
	game.get_node("Player").process_mode = Node.PROCESS_MODE_DISABLED
	var eye := game.get_node("Player/Lens") as Camera3D
	eye.make_current()
	eye.look_at_from_position(Vector3(-25.0, 4.8, 36.0), Vector3(-18.9, 1.0, 29.6))
	return true

func set_up_targets() -> bool:
	var ocean := game.get_node("WatchStation/Weather/Sea") as MeshInstance3D
	water = ocean.material_override as ShaderMaterial
	for child in ocean.get_node("FoamTransport").get_children():
		if child is not SubViewport: continue
		var target := child as SubViewport
		var texture := target.get_texture().get_rid()
		targets[texture] = target
		samples[texture] = []
		publications[texture] = 0
		markers[str(target.get_viewport_rid().get_id())] = texture
		RenderingServer.viewport_set_measure_render_time(target.get_viewport_rid(), true)
	return targets.size() == 2 and water != null

func record_publication() -> bool:
	var history := water.get_shader_parameter("foam_history") as Texture2D
	if history == null: return false
	var rid := history.get_rid()
	RenderingServer.call_on_render_thread(record_gpu_markers)
	if rid == previous: return true
	previous = rid
	var target: SubViewport = targets[rid]
	var draws := target.get_render_info(Viewport.RENDER_INFO_TYPE_CANVAS, Viewport.RENDER_INFO_DRAW_CALLS_IN_FRAME)
	if draws != 1: return false
	publications[rid] += 1
	return true

func record_gpu_markers() -> void:
	var device := RenderingServer.get_rendering_device()
	var frame := device.get_captured_timestamps_frame()
	mutex.lock()
	if frame != last_gpu_frame:
		var begins: Dictionary[String, int] = {}
		for i in device.get_captured_timestamps_count():
			var tag := device.get_captured_timestamp_name(i)
			if not tag.begins_with("vp_"): continue
			var id := tag.get_slice("_", 2)
			if not markers.has(id): continue
			var ns := device.get_captured_timestamp_gpu_time(i)
			if tag.begins_with("vp_begin_"):
				begins[id] = ns
			elif tag.begins_with("vp_end_") and begins.has(id) and ns > begins[id]:
				samples[markers[id]].append((ns - begins[id]) / NS_PER_MS)
		last_gpu_frame = frame
	captured_frames += 1
	mutex.unlock()

func get_capture_count() -> int:
	mutex.lock()
	var count := captured_frames
	mutex.unlock()
	return count

func report() -> bool:
	var combined: Array = []
	for rid in targets:
		var values: Array = samples[rid]
		if values.is_empty() or absi(values.size() - publications[rid]) > 1:
			push_error("GPU capture count did not match the target publications.")
			return false
		var target: SubViewport = targets[rid]
		print("Foam target %s %s, %s publications, P50 %.3f ms, P95 %.3f ms." %
				[target.name, target.size, values.size(), percentile(values, 0.5), percentile(values, 0.95)])
		combined.append_array(values)
	var expected := SAMPLE_FRAMES * HISTORY_HZ / float(TEST_HZ)
	print("Complete coastal + offshore transport, %s publications, P50 %.3f ms, P95 %.3f ms." %
			[combined.size(), percentile(combined, 0.5), percentile(combined, 0.95)])
	if absf(combined.size() - expected) > 1:
		push_error("Unexpected publication count; run with --fixed-fps 60.")
		return false
	return true

func percentile(values: Array, fraction: float) -> float:
	values.sort()
	return values[ceili(fraction * values.size()) - 1]

func fail(message: String) -> void:
	push_error(message)
	quit(1)
