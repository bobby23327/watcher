layout(local_size_x=8, local_size_y=8) in;
layout(set=0, binding=0) uniform sampler2DMS scene_depth;
layout(set=0, binding=1, r32f) uniform writeonly image2D cloud_depth;
layout(set=0, binding=2, r32f) uniform writeonly image2D aurora_coverage;
layout(push_constant, std430) uniform DepthPass { uint write_aurora; };

float farthest_depth(ivec2 pixel) {
	float depth = 1.0;
	for (int sample_id = 0; sample_id < textureSamples(scene_depth); sample_id++) {
		depth = min(depth, texelFetch(scene_depth, pixel, sample_id).r);
	}
	return depth;
}

void main() {
	ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
	if (any(greaterThanEqual(pixel, imageSize(cloud_depth)))) return;
	ivec2 first = pixel * 2;
	ivec2 last = min(first + 1, textureSize(scene_depth) - 1);
	if (write_aurora != 0u) {
		// Aurora tests only whether a full-resolution pixel contains sky. Keep four bits per footprint.
		vec4 depths = vec4(farthest_depth(first), farthest_depth(ivec2(last.x, first.y)),
			farthest_depth(ivec2(first.x, last.y)), farthest_depth(last));
		float mask = dot(vec4(greaterThan(depths, vec4(0.0))), vec4(1.0, 2.0, 4.0, 8.0));
		imageStore(aurora_coverage, pixel, vec4(mask));
		imageStore(cloud_depth, pixel, vec4(min(min(depths.x, depths.y), min(depths.z, depths.w))));
		return;
	}
	float depth = farthest_depth(last);
	if (depth > 0.0 && first.x < last.x) depth = min(depth, farthest_depth(ivec2(first.x, last.y)));
	if (depth > 0.0 && first.y < last.y) depth = min(depth, farthest_depth(ivec2(last.x, first.y)));
	if (depth > 0.0 && all(lessThan(first, last))) depth = min(depth, farthest_depth(first));
	imageStore(cloud_depth, pixel, vec4(depth));
}
