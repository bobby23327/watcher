extends SceneTree

const STRIP := preload("res://world/materials/oil_paint/quadrant_moments.glsl")
const TILE := preload("res://world/materials/oil_paint/quadrant_tile.glsl")
const PAIR := preload("res://world/materials/oil_paint/quadrant_pair.glsl")
const SIZE := Vector2i(37, 21)
const CASES := [0, 1, 5, 8, 9, 10]
const WIDE_CASES := [65, 96]
const STRIPE_LANES := 64
const PROJECTION := [0.0, -1.0, 1.0, 0.0]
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
	for radius: int in WIDE_CASES:
		passed = verify_wide_radius(strips, strips_pipeline, source, radius) and passed
	passed = verify_paired_windows(strips, strips_pipeline, source) and passed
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
	var baseline := strip_moments(strip, strip_pipe, src, radius)
	var result := fields(extent)
	result.append(image(SIZE, RGBA16))
	var projection := PackedFloat32Array(PROJECTION).to_byte_array()
	var tile_info := PackedInt32Array([SIZE.x, SIZE.y, radius, 0]).to_byte_array()
	dispatch(tile, tile_pipe, src, result, (extent + Vector2i(15, 7)) / Vector2i(16, 8), tile_info + projection)
	rd.submit()
	rd.sync()
	if rd.texture_get_data(src[0], 0) != rd.texture_get_data(result[2], 0):
		push_error("The native HDR snapshot differs from the input frame.")
		return false
	return compare_quadrants(radius, baseline, result)

func verify_paired_windows(strip: RID, strip_pipe: RID, src: Array[RID]) -> bool:
	var pair := keep(rd.shader_create_from_spirv(PAIR.get_spirv()))
	var pipeline := keep(rd.compute_pipeline_create(pair))
	for radii: Vector2i in [Vector2i(5, 2), Vector2i(10, 4)]:
		if not compare_paired_windows(strip, strip_pipe, pair, pipeline, src, radii): return false
	return true

func compare_paired_windows(strip: RID, strip_pipe: RID, pair: RID, pipeline: RID, src: Array[RID], radii: Vector2i) -> bool:
	const FULL_DEPTH_LIMIT := 512.0
	var extent := SIZE + Vector2i.ONE * radii.x
	var coarse_reference := strip_moments(strip, strip_pipe, src, radii.x)
	var fine_reference := strip_moments(strip, strip_pipe, src, radii.y)
	var coarse := fields(extent)
	var fine := fields(SIZE + Vector2i.ONE * radii.y)
	var snapshot := image(SIZE, RGBA16)
	var window := PackedInt32Array([SIZE.x, SIZE.y, radii.x, 0]).to_byte_array()
	window.encode_float(12, FULL_DEPTH_LIMIT)
	var projection := PackedFloat32Array(PROJECTION).to_byte_array()
	var fine_window := PackedInt32Array([radii.y, 1, 0, 0]).to_byte_array()
	var outputs: Array[RID] = [coarse[0], coarse[1], snapshot, fine[0], fine[1]]
	dispatch(pair, pipeline, src, outputs, (extent + Vector2i(15, 7)) / Vector2i(16, 8), window + projection + fine_window)
	rd.submit()
	rd.sync()
	if rd.texture_get_data(src[0], 0) != rd.texture_get_data(snapshot, 0):
		push_error("The paired windows must publish the HDR input unchanged.")
		return false
	return compare_quadrants(radii.x, coarse_reference, coarse) and compare_quadrants(radii.y, fine_reference, fine)

func strip_moments(strip: RID, pipeline: RID, src: Array[RID], radius: int) -> Array[RID]:
	var extent := SIZE + Vector2i.ONE * radius
	var rows := fields(Vector2i(extent.x, SIZE.y))
	var boxes := fields(extent)
	var projection := PackedFloat32Array(PROJECTION).to_byte_array()
	var info := PackedFloat32Array([SIZE.x, SIZE.y, radius, 0])
	var columns := ceili(float(extent.x) / STRIPE_LANES)
	var bands := ceili(float(extent.y) / STRIPE_LANES)
	dispatch(strip, pipeline, src, rows, Vector2i(columns, SIZE.y), info.to_byte_array() + projection)
	info[3] = 1
	dispatch(strip, pipeline, rows, boxes, Vector2i(bands, extent.x), info.to_byte_array() + projection)
	return boxes

func verify_wide_radius(strip: RID, pipeline: RID, src: Array[RID], radius: int) -> bool:
	var extent := SIZE + Vector2i.ONE * radius
	var raw := Image.create_from_data(SIZE.x, SIZE.y, false, Image.FORMAT_RGBAH, rd.texture_get_data(src[0], 0))
	var depth := rd.texture_get_data(src[1], 0).to_float32_array()
	var boxes := strip_moments(strip, pipeline, src, radius)
	rd.submit()
	rd.sync()
	var moments := Image.create_from_data(extent.x, extent.y, false, Image.FORMAT_RGBAF, rd.texture_get_data(boxes[0], 0))
	var bounds := Image.create_from_data(extent.x, extent.y, false, Image.FORMAT_RGH, rd.texture_get_data(boxes[1], 0))
	for p: Vector2i in [Vector2i.ZERO, SIZE - Vector2i.ONE, Vector2i(65, 71), extent - Vector2i.ONE]:
		if not verify_wide_box(p, radius, raw, depth, moments.get_pixelv(p), bounds.get_pixelv(p)):
			push_error("Wide Kuwahara moments differ from the CPU reference at %s for radius %d." % [p, radius])
			return false
	print("Kuwahara radius ", radius, ": wide halo matches the CPU reference")
	return true

func verify_wide_box(p: Vector2i, radius: int, raw: Image, depth: PackedFloat32Array, moments: Color, bounds: Color) -> bool:
	var sums := PackedFloat64Array([0.0, 0.0, 0.0])
	var squares := 0.0
	var nearest := INF
	var farthest := 0.0
	for y in range(p.y - radius, p.y + 1):
		for x in range(p.x - radius, p.x + 1):
			var sample := Vector2i(x, y).clamp(Vector2i.ZERO, SIZE - Vector2i.ONE)
			var color := raw.get_pixelv(sample)
			var distance := 1.0 / depth[sample.y * SIZE.x + sample.x]
			sums[0] += sqrt(color.r)
			sums[1] += sqrt(color.g)
			sums[2] += sqrt(color.b)
			squares += color.r + color.g + color.b
			nearest = minf(nearest, distance)
			farthest = maxf(farthest, distance)
	var count := float((radius + 1) * (radius + 1))
	var mean := Vector3(sums[0], sums[1], sums[2]) / count
	var variance := maxf(0.0, squares / count - mean.length_squared())
	var error := Vector3(moments.r, moments.g, moments.b).distance_to(mean)
	const MOMENT_TOLERANCE := 0.001
	const HALF_RELATIVE_TOLERANCE := 0.001
	var passed := error < MOMENT_TOLERANCE and absf(moments.a - variance) < MOMENT_TOLERANCE \
		and absf(bounds.r - nearest) < nearest * HALF_RELATIVE_TOLERANCE \
		and absf(bounds.g - farthest) < farthest * HALF_RELATIVE_TOLERANCE
	if not passed:
		print("Mean error ", error, ", variance ", moments.a, " / ", variance,
			", depth ", Vector2(bounds.r, bounds.g), " / ", Vector2(nearest, farthest))
	return passed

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
