extends RefCounted

const NS_PER_MS := 1000000.0
const SCREEN_MIP_TAG := "South Bay Screen Mips "
const COPY := "Copy Screen Texture"
const DEPTH := "Copy Depth Texture"
const TRANSPARENT := "Render 3D Transparent Pass"
const RESOLVE := "Resolve"
const RENDER_BUFFERS := &"render_buffers"
const SCREEN_BACK_BUFFER := &"blur_0"
const GLOW_BACK_BUFFER := &"blur_1"
const SCREEN_USAGE := RenderingDevice.TEXTURE_USAGE_SAMPLING_BIT | RenderingDevice.TEXTURE_USAGE_CAN_COPY_TO_BIT | RenderingDevice.TEXTURE_USAGE_STORAGE_BIT

class ScreenBuffer extends CompositorEffect:
	var extent: Vector2i
	var copy_only: bool

	func _init(target_size: Vector2i, control: bool) -> void:
		extent = target_size
		copy_only = control
		effect_callback_type = EFFECT_CALLBACK_TYPE_PRE_OPAQUE if copy_only else EFFECT_CALLBACK_TYPE_PRE_TRANSPARENT

	func _render_callback(_stage: int, data: RenderData) -> void:
		var buffers := data.get_render_scene_buffers() as RenderSceneBuffersRD
		if buffers == null or buffers.get_internal_size() != extent: return
		if copy_only:
			allocate_single_level(buffers)
		elif buffers.has_texture(RENDER_BUFFERS, SCREEN_BACK_BUFFER):
			var levels := buffers.get_texture_format(RENDER_BUFFERS, SCREEN_BACK_BUFFER).mipmaps
			RenderingServer.get_rendering_device().capture_timestamp(SCREEN_MIP_TAG + str(levels))

	func allocate_single_level(buffers: RenderSceneBuffersRD) -> void:
		if buffers.has_texture(RENDER_BUFFERS, SCREEN_BACK_BUFFER): return
		var color := buffers.get_texture_format(RENDER_BUFFERS, &"color")
		var half_extent := extent / 2
		var glow_mips := mip_count(half_extent)
		# Forward+ reuses this attachment for its scene copy and leaves the separate glow buffer fully allocated.
		buffers.create_texture(RENDER_BUFFERS, SCREEN_BACK_BUFFER, color.format, SCREEN_USAGE,
			RenderingDevice.TEXTURE_SAMPLES_1, extent, 1, 1, true, false)
		buffers.create_texture(RENDER_BUFFERS, GLOW_BACK_BUFFER, color.format, SCREEN_USAGE,
			RenderingDevice.TEXTURE_SAMPLES_1, half_extent, 1, glow_mips, true, false)

	static func mip_count(extent: Vector2i) -> int:
		return int(floor(log(maxi(extent.x, extent.y)) / log(2.0)))

var _root_begin: String
var _root_end: String
var _expected_mips: int
var _full_mips: int
var _allocator: ScreenBuffer
var _samples := {}
var _mutex := Mutex.new()

func install(eye: Camera3D, viewport: Viewport, extent: Vector2i, probe_copy: bool) -> void:
	var rid := viewport.get_viewport_rid().get_id()
	_root_begin = "vp_begin_" + str(rid)
	_root_end = "vp_end_" + str(rid)
	_full_mips = ScreenBuffer.mip_count(extent)
	_expected_mips = _full_mips
	var effects: Array[CompositorEffect] = eye.compositor.compositor_effects.duplicate()
	if probe_copy:
		_allocator = ScreenBuffer.new(extent, true)
		_allocator.enabled = false
		effects.push_front(_allocator)
	effects.push_front(ScreenBuffer.new(extent, false))
	var compositor := Compositor.new()
	compositor.compositor_effects = effects
	eye.compositor = compositor

func set_copy_only(copy_only: bool) -> void:
	_allocator.enabled = copy_only
	_expected_mips = 1 if copy_only else _full_mips

func clear() -> void:
	_mutex.lock()
	_samples.clear()
	_mutex.unlock()

func samples() -> Array:
	_mutex.lock()
	var rows := _samples.values()
	_mutex.unlock()
	return rows

func collect() -> void:
	var rd := RenderingServer.get_rendering_device()
	var frame := rd.get_captured_timestamps_frame()
	var stamps := root_stages(rd)
	if stamps.size() != 4: return
	var screen := (float(stamps[DEPTH]) - float(stamps[COPY])) / NS_PER_MS
	var transparent := (float(stamps[RESOLVE]) - float(stamps[TRANSPARENT])) / NS_PER_MS
	if screen <= 0.0 or transparent <= 0.0: return
	_mutex.lock()
	_samples[frame] = {"screen_ms": screen, "transparent_ms": transparent, "screen_mips": _expected_mips}
	_mutex.unlock()

func root_stages(rd: RenderingDevice) -> Dictionary:
	var inside := false
	var mips := 0
	var stamps := {}
	for index in rd.get_captured_timestamps_count():
		var name := rd.get_captured_timestamp_name(index)
		if name == _root_begin:
			inside = true
		elif name == _root_end:
			break
		elif inside:
			name = name.trim_prefix("-").strip_edges()
			if name in [COPY, DEPTH, TRANSPARENT, RESOLVE]:
				stamps[name] = rd.get_captured_timestamp_gpu_time(index)
			elif name.begins_with(SCREEN_MIP_TAG):
				mips = name.trim_prefix(SCREEN_MIP_TAG).to_int()
	return stamps if mips == _expected_mips else {}
