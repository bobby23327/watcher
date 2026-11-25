extends RefCounted

const MARKER := preload("res://tests/wading/WadingPassMarker.cs")
const TOKEN := "wading.frame."
var mutex := Mutex.new()
var captures := {}
var previous_frame := -1
var root_begin: String
var root_end: String

func attach(camera: Camera3D, label: String) -> void:
	var compositor := camera.compositor
	if compositor == null:
		compositor = Compositor.new()
		camera.compositor = compositor
	var effects := compositor.compositor_effects
	for begin: bool in [true, false]:
		var marker := MARKER.new()
		marker.Configure(label, begin)
		effects.append(marker)
	compositor.compositor_effects = effects

func configure_root(view: Viewport) -> void:
	var rid := view.get_viewport_rid()
	RenderingServer.viewport_set_measure_render_time(rid, true)
	root_begin = "vp_begin_" + str(rid.get_id())
	root_end = "vp_end_" + str(rid.get_id())

func mark(token: int) -> void:
	var tag := TOKEN + str(token)
	RenderingServer.call_on_render_thread(func(): RenderingServer.get_rendering_device().capture_timestamp(tag))

func poll() -> void:
	RenderingServer.call_on_render_thread(read)

func read() -> void:
	var rd := RenderingServer.get_rendering_device()
	var frame := rd.get_captured_timestamps_frame()
	if frame == previous_frame: return
	previous_frame = frame
	var token := -1
	var row := {"rd_frame": frame}
	for i in rd.get_captured_timestamps_count():
		var name := rd.get_captured_timestamp_name(i)
		if name.begins_with(TOKEN):
			token = int(name.trim_prefix(TOKEN))
			name = "frame"
		elif name == root_begin: name = "root.begin"
		elif name == root_end: name = "root.end"
		elif not name.begins_with("wading."): continue
		else: name = name.trim_prefix("wading.")
		if row.has(name):
			row["duplicate"] = name
		row[name] = [rd.get_captured_timestamp_cpu_time(i), rd.get_captured_timestamp_gpu_time(i)]
	if token < 0: return
	# GPU clocks can exceed JSON's exact double range. Subtract the integer origin before serialization.
	var epoch: int = row.frame[1]
	for key: String in row:
		if row[key] is Array: row[key][1] -= epoch
	row["gpu_epoch_ns"] = str(epoch)
	mutex.lock()
	captures[token] = row
	mutex.unlock()

func snapshot() -> Dictionary:
	mutex.lock()
	var copy := captures.duplicate()
	mutex.unlock()
	return copy
