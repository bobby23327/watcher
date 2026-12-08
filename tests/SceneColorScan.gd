extends CompositorEffect

const WORKGROUP := 16
const KERNEL := """
#version 450
layout(local_size_x = 16, local_size_y = 16) in;
layout(set = 0, binding = 0) uniform sampler2D scene_color;
layout(std430, set = 0, binding = 1) buffer Counts { uint nonfinite; uint negative; };
void main() {
	ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
	if (any(greaterThanEqual(pixel, textureSize(scene_color, 0)))) return;
	vec3 rgb = texelFetch(scene_color, pixel, 0).rgb;
	if (any(isnan(rgb)) || any(isinf(rgb))) atomicAdd(nonfinite, 1);
	// Allow small numerical undershoot in scene lighting.
	if (any(lessThan(rgb, vec3(-0.1)))) atomicAdd(negative, 1);
}
"""

var frames := 0
var shader: RID
var pipeline: RID
var sampler: RID
var counts: RID

func _init(stage: EffectCallbackType) -> void:
	effect_callback_type = stage
	access_resolved_color = true

func initialize(rd: RenderingDevice) -> void:
	var source := RDShaderSource.new()
	source.source_compute = KERNEL
	var spirv := rd.shader_compile_spirv_from_source(source)
	if not spirv.compile_error_compute.is_empty():
		push_error(spirv.compile_error_compute)
		return
	shader = rd.shader_create_from_spirv(spirv)
	pipeline = rd.compute_pipeline_create(shader)
	sampler = rd.sampler_create(RDSamplerState.new())
	var initial := PackedInt32Array([0, 0]).to_byte_array()
	counts = rd.storage_buffer_create(initial.size(), initial)

func _render_callback(_stage: int, data: RenderData) -> void:
	var rd := RenderingServer.get_rendering_device()
	if not rd.compute_pipeline_is_valid(pipeline):
		initialize(rd)
		if not rd.compute_pipeline_is_valid(pipeline): return
	var buffers: RenderSceneBuffersRD = data.get_render_scene_buffers()
	var texture := RDUniform.new()
	texture.uniform_type = RenderingDevice.UNIFORM_TYPE_SAMPLER_WITH_TEXTURE
	texture.binding = 0
	texture.add_id(sampler)
	texture.add_id(buffers.get_color_layer(0))
	var storage := RDUniform.new()
	storage.uniform_type = RenderingDevice.UNIFORM_TYPE_STORAGE_BUFFER
	storage.binding = 1
	storage.add_id(counts)
	var uniforms := UniformSetCacheRD.get_cache(shader, 0, [texture, storage])
	var size := buffers.get_internal_size()
	if not rd.uniform_set_is_valid(uniforms) or size.x <= 0 or size.y <= 0:
		return
	var cmd := rd.compute_list_begin()
	if cmd == RenderingDevice.INVALID_ID:
		return
	rd.compute_list_bind_compute_pipeline(cmd, pipeline)
	rd.compute_list_bind_uniform_set(cmd, uniforms, 0)
	rd.compute_list_dispatch(cmd, ceili(float(size.x) / WORKGROUP), ceili(float(size.y) / WORKGROUP), 1)
	rd.compute_list_end()
	frames += 1

func finish() -> PackedInt32Array:
	var rd := RenderingServer.get_rendering_device()
	var totals := PackedInt32Array()
	if counts.is_valid(): totals = rd.buffer_get_data(counts).to_int32_array()
	for handle in [counts, sampler, shader]:
		if handle.is_valid(): rd.free_rid(handle)
	return totals
