layout(std140, set=0, binding=0) uniform CloudCamera {
	mat4 world_from_clip;
	mat4 previous_world_from_clip;
	mat4 previous_clip_from_world;
	vec4 eye_m; // Observer XYZ in metres, wall travel since the prior view in km.
	vec4 previous_eye_m;
	vec4 flow_km; // Deck XZ, convective cell XZ.
	vec4 temporal; // Checkerboard phase, blue-noise time slice, blue-noise mode, orthographic projection.
	vec4 view_lighting; // Background energy, sun shafts enabled, cloud beam cutoff km, full trace.
	vec4 beacon_lens;
	vec4 beacon_axis;
	vec4 beacon_radiance;
};

#ifdef CLOUD_MSAA
layout(set=0, binding=2) uniform sampler2DMS scene_depth;
#else
layout(set=0, binding=2) uniform sampler2D scene_depth;
#endif

const float CLOUD_VISIBLE_KM = 112.0;
const float SKY_DEPTH_KM = 128.0;
const float WORLD_TO_KM = 0.001;

ivec2 scene_size() {
#ifdef CLOUD_MSAA
	return textureSize(scene_depth);
#else
	return textureSize(scene_depth, 0);
#endif
}

float opaque_depth(ivec2 pixel) {
#ifdef CLOUD_MSAA
	// Preserve sky samples at silhouettes. The resolve tests every MSAA sample separately.
	float depth = 1.0;
	for (int i = 0; i < textureSamples(scene_depth); i++) {
		depth = min(depth, texelFetch(scene_depth, pixel, i).r);
	}
	return depth;
#else
	return texelFetch(scene_depth, pixel, 0).r;
#endif
}

bool same_opaque_depth(float a, float b) {
	const float absolute_tolerance_km = 0.009;
	const float relative_tolerance = 0.10;
	return abs(a - b) < max(absolute_tolerance_km, relative_tolerance * min(a, b));
}

vec3 unproject_world(vec2 uv, float depth, mat4 inverse_projection) {
	vec4 world = inverse_projection * vec4(uv * 2.0 - 1.0, depth, 1.0);
	return world.xyz / world.w;
}

vec3 ray_origin(vec2 uv, mat4 inverse_projection, vec3 eye) {
	return temporal.w > 0.5 ? unproject_world(uv, 1.0, inverse_projection) : eye;
}

vec3 world_ray(vec2 uv, mat4 inverse_projection, vec3 origin) {
	return normalize(unproject_world(uv, 0.5, inverse_projection) - origin);
}

float scene_distance_km(vec2 uv, vec3 origin, float depth) {
	if (depth <= 0.0) { return SKY_DEPTH_KM; }
	return min(SKY_DEPTH_KM, length(unproject_world(uv, depth, world_from_clip) - origin) * WORLD_TO_KM);
}
