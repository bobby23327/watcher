layout(local_size_x=8, local_size_y=8) in;
layout(set=0, binding=0) uniform sampler2DMS scene_depth;
layout(set=0, binding=1, r32f) uniform writeonly image2D cloud_depth;
layout(set=0, binding=2, r32f) uniform writeonly image2D aurora_coverage;
layout(push_constant, std430) uniform DepthPass { uint write_aurora; };

float farthest_depth(ivec2 pixel, int samples) {
	float depth = texelFetch(scene_depth, pixel, 0).r;
	// The default 2x target needs no sample-count loop, even along silhouettes.
	if (samples == 2) { return min(depth, texelFetch(scene_depth, pixel, 1).r); }
	// Reverse-Z sky already supplies the minimum across every sample.
	for (int sample_id = 1; sample_id < samples && depth > 0.0; sample_id++) {
		depth = min(depth, texelFetch(scene_depth, pixel, sample_id).r);
	}
	return depth;
}

void main() {
	ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
	if (any(greaterThanEqual(pixel, imageSize(cloud_depth)))) return;
	ivec2 first = pixel * 2;
	ivec2 last = min(first + 1, textureSize(scene_depth) - 1);
	int samples = textureSamples(scene_depth);
	if (write_aurora != 0u) {
		// Aurora tests only whether a full-resolution pixel contains sky. Keep four bits per footprint.
		vec4 depths = vec4(farthest_depth(first, samples), farthest_depth(ivec2(last.x, first.y), samples),
			farthest_depth(ivec2(first.x, last.y), samples), farthest_depth(last, samples));
		float mask = dot(vec4(greaterThan(depths, vec4(0.0))), vec4(1.0, 2.0, 4.0, 8.0));
		imageStore(aurora_coverage, pixel, vec4(mask));
		imageStore(cloud_depth, pixel, vec4(min(min(depths.x, depths.y), min(depths.z, depths.w))));
		return;
	}
	float depth = farthest_depth(last, samples);
	if (depth > 0.0 && first.x < last.x) depth = min(depth, farthest_depth(ivec2(first.x, last.y), samples));
	if (depth > 0.0 && first.y < last.y) depth = min(depth, farthest_depth(ivec2(last.x, first.y), samples));
	if (depth > 0.0 && all(lessThan(first, last))) depth = min(depth, farthest_depth(first, samples));
	imageStore(cloud_depth, pixel, vec4(depth));
}
