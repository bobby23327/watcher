extends SceneTree

const STRIP := preload("res://world/materials/oil_paint/quadrant_moments.glsl")
const TILE := preload("res://world/materials/oil_paint/quadrant_tile.glsl")
const SIZE := Vector2i(37, 21)
const CASES := [0, 1, 5, 8]
const RGBA32 := RenderingDevice.DATA_FORMAT_R32G32B32A32_SFLOAT
const RGBA16 := RenderingDevice.DATA_FORMAT_R16G16B16A16_SFLOAT
const RG16 := RenderingDevice.DATA_FORMAT_R16G16_SFLOAT

var rd: RenderingDevice
var handles: Array[RID] = []
var sampler: RID

func _initialize() -> void:
	call_deferred("check")

func check() -> void:
	rd = RenderingServer.create_local_rendering_device()
	if not rd:
		push_error("Oil-paint quadrant comparison requires a graphics device.")
		quit(1)
		return
	sampler = keep(rd.sampler_create(RDSamplerState.new()))
	var strips := keep(rd.shader_create_from_spirv(STRIP.get_spirv()))
	var tile := keep(rd.shader_create_from_spirv(TILE.get_spirv()))
	var strips_pipeline := keep(rd.compute_pipeline_create(strips))
	var tile_pipeline := keep(rd.compute_pipeline_create(tile))
	var source := make_inputs()
	var passed := true
	for radius: int in CASES:
		passed = compare(strips, strips_pipeline, tile, tile_pipeline, source, radius) and passed
	handles.reverse()
	for handle in handles: rd.free_rid(handle)
	rd.free()
	quit(0 if passed else 1)

func keep(handle: RID) -> RID:
	handles.push_back(handle)
	return handle

func image(size: Vector2i, format: RenderingDevice.DataFormat, data: Array[PackedByteArray] = []) -> RID:
	var spec := RDTextureFormat.new()
	spec.width = size.x
	spec.height = size.y
	spec.format = format
	spec.usage_bits = RenderingDevice.TEXTURE_USAGE_SAMPLING_BIT | RenderingDevice.TEXTURE_USAGE_STORAGE_BIT | RenderingDevice.TEXTURE_USAGE_CAN_COPY_FROM_BIT
	return keep(rd.texture_create(spec, RDTextureView.new(), data))

func make_inputs() -> Array[RID]:
	var pigment := PackedFloat32Array()
	var depth := PackedFloat32Array()
	for y in SIZE.y:
		for x in SIZE.x:
			var texel := (x * 13 + y * 17 + x * y) % 57
			pigment.append_array(PackedFloat32Array([texel / 6.0, 1.0 / (texel + 1.0), y / 13.0, 1.0]))
			depth.append(1.0 / (0.2 + texel * 1.5 + (360.0 if x > 17 else 0.0)))
	var hdr := Image.create_from_data(SIZE.x, SIZE.y, false, Image.FORMAT_RGBAF, pigment.to_byte_array())
	hdr.convert(Image.FORMAT_RGBAH)
	return [image(SIZE, RGBA16, [hdr.get_data()]), image(SIZE, RenderingDevice.DATA_FORMAT_R32_SFLOAT, [depth.to_byte_array()])]

func fields(size: Vector2i) -> Array[RID]:
	return [image(size, RGBA32), image(size, RG16)]

func dispatch(shader: RID, pipeline: RID, src: Array[RID], dst: Array[RID], groups: Vector2i, constants: PackedByteArray) -> void:
	var bindings: Array[RDUniform] = []
	for slot in 2 + dst.size():
		var u := RDUniform.new()
		u.binding = slot
		var sampled := slot == 1 or (slot == 0 and dst.size() == 2)
		u.uniform_type = RenderingDevice.UNIFORM_TYPE_SAMPLER_WITH_TEXTURE if sampled else RenderingDevice.UNIFORM_TYPE_IMAGE
		if sampled: u.add_id(sampler)
		u.add_id(src[slot] if slot < 2 else dst[slot - 2])
		bindings.append(u)
	var set_id := keep(rd.uniform_set_create(bindings, shader, 0))
	var list := rd.compute_list_begin()
	rd.compute_list_bind_compute_pipeline(list, pipeline)
	rd.compute_list_bind_uniform_set(list, set_id, 0)
	rd.compute_list_set_push_constant(list, constants, constants.size())
	rd.compute_list_dispatch(list, groups.x, groups.y, 1)
	rd.compute_list_end()

func compare(strip: RID, strip_pipe: RID, tile: RID, tile_pipe: RID, src: Array[RID], radius: int) -> bool:
	var extent := SIZE + Vector2i.ONE * radius
	var rows := fields(Vector2i(extent.x, SIZE.y))
	var baseline := fields(extent)
	var result := fields(extent)
	result.append(image(SIZE, RGBA16))
	var projection := PackedFloat32Array([0.0, -1.0, 1.0, 0.0]).to_byte_array()
	var info := PackedFloat32Array([SIZE.x, SIZE.y, radius, 0])
	dispatch(strip, strip_pipe, src, rows, Vector2i(ceili(extent.x / 64.0), SIZE.y), info.to_byte_array() + projection)
	info[3] = 1
	dispatch(strip, strip_pipe, rows, baseline, Vector2i(ceili(extent.y / 64.0), extent.x), info.to_byte_array() + projection)
	var tile_info := PackedInt32Array([SIZE.x, SIZE.y, radius, 0]).to_byte_array()
	dispatch(tile, tile_pipe, src, result, (extent + Vector2i(15, 7)) / Vector2i(16, 8), tile_info + projection)
	rd.submit()
	rd.sync()
	if rd.texture_get_data(src[0], 0) != rd.texture_get_data(result[2], 0):
		push_error("The native HDR snapshot differs from the input frame.")
		return false
	return compare_quadrants(radius, baseline, result)

func compare_quadrants(radius: int, baseline: Array[RID], result: Array[RID]) -> bool:
	var original := rd.texture_get_data(baseline[0], 0).to_float32_array()
	var fused := rd.texture_get_data(result[0], 0).to_float32_array()
	var peak := 0.0
	for i in original.size(): peak = maxf(peak, absf(original[i] - fused[i]))
	var equal_depth := rd.texture_get_data(baseline[1], 0) == rd.texture_get_data(result[1], 0)
	print("Kuwahara radius ", radius, ": max moment difference ", peak, ", identical depth intervals ", equal_depth)
	if peak > 0.00001 or not equal_depth:
		push_error("Tiled moments must preserve all HDR quadrants and depth comparisons, including clamped edge pixels.")
		return false
	return true
