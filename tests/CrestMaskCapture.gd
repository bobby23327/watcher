extends RefCounted

const MASK_SIDE := 144
const MASK_BYTES := MASK_SIDE * MASK_SIDE
const RG8_CHANNELS := 2
const READBACK_LIMIT_MS := 10000
var images: Dictionary[int, PackedByteArray] = {}
var error_message := ""

func request(frame: int, texture: Texture2D) -> void:
	RenderingServer.call_on_render_thread(_read_on_render_thread.bind(frame, texture.get_rid()))

func _read_on_render_thread(frame: int, texture: RID) -> void:
	var rd := RenderingServer.get_rendering_device()
	var rid := RenderingServer.texture_get_rd_texture(texture)
	if not rid.is_valid():
		_fail.call_deferred("Missing live crest GPU texture.")
		return
	var format := rd.texture_get_format(rid).format
	if format not in [RenderingDevice.DATA_FORMAT_R8_UNORM, RenderingDevice.DATA_FORMAT_R8G8_UNORM]:
		_fail.call_deferred("Unsupported crest mask format %d at frame %d." % [format, frame])
		return
	var error := rd.texture_get_data_async(rid, 0, _received.bind(frame, format))
	if error != OK: _fail.call_deferred("Crest mask readback failed: " + error_string(error))

func _received(bytes: PackedByteArray, frame: int, format: RenderingDevice.DataFormat) -> void:
	_store.call_deferred(frame, bytes, format)

func _store(frame: int, bytes: PackedByteArray, format: RenderingDevice.DataFormat) -> void:
	if images.has(frame):
		_fail("Duplicate crest mask readback for frame " + str(frame))
		return
	var channels := RG8_CHANNELS if format == RenderingDevice.DATA_FORMAT_R8G8_UNORM else 1
	if bytes.size() != MASK_BYTES * channels:
		_fail("Unexpected crest mask size %d at frame %d." % [bytes.size(), frame])
		return
	if channels == 1:
		images[frame] = bytes
		return
	# Only red represents impact at the rolling tip. Green carries the independent beach spill field.
	var mask := Image.create_from_data(MASK_SIDE, MASK_SIDE, false, Image.FORMAT_RG8, bytes)
	mask.convert(Image.FORMAT_R8)
	images[frame] = mask.get_data()

func _fail(message: String) -> void:
	error_message = message

func wait_for_frames(count: int) -> void:
	var deadline := Time.get_ticks_msec() + READBACK_LIMIT_MS
	while images.size() < count and error_message.is_empty():
		if Time.get_ticks_msec() >= deadline:
			_fail("Incomplete crest mask readback: %d/%d" % [images.size(), count])
			return
		await RenderingServer.frame_post_draw

static func tip_pixels(mesh: MultiMesh, domain: Vector4) -> PackedInt32Array:
	var pixels := PackedInt32Array()
	for i in mesh.visible_instance_count:
		var origin := mesh.get_instance_transform(i).origin
		var uv := (Vector2(origin.x, origin.z) - Vector2(domain.x, domain.y)) * domain.z + Vector2.ONE * 0.5
		var p := Vector2i((uv * MASK_SIDE).floor())
		if Rect2i(0, 0, MASK_SIDE, MASK_SIDE).has_point(p): pixels.append(p.y * MASK_SIDE + p.x)
	return pixels

func tip_peak(frame: int, pixels: PackedInt32Array) -> int:
	var peak := 0
	var bytes := images[frame]
	for i in pixels: peak = maxi(peak, bytes[i])
	return peak
