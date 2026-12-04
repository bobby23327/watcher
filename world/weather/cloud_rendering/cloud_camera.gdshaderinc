layout(std140, set=0, binding=0) uniform CloudCamera {
	mat4 world_from_clip;
	mat4 previous_world_from_clip;
	mat4 previous_clip_from_world;
	vec4 eye_m; // Observer XYZ in metres.
	vec4 previous_eye_m;
	vec4 flow_km; // Deck XZ, convective cell XZ.
	vec4 temporal; // Checkerboard phase, blue-noise time slice, blue-noise mode, orthographic projection.
	vec4 view_lighting; // Background energy, primary view (sun shafts enabled), cloud beam cutoff km, trace mode.
	vec4 beacon_lens;
	vec4 beacon_axis;
	vec4 beacon_radiance;
	vec4 history_control; // Cloud wall XZ travel km, accumulation enabled, transient light flags.
};

#ifdef CLOUD_MSAA
layout(set=0, binding=2) uniform sampler2DMS scene_depth;
#else
layout(set=0, binding=2) uniform sampler2D scene_depth;
#endif

const float CLOUD_VISIBLE_KM = 112.0;
const float SKY_DEPTH_KM = 128.0;
const float WORLD_TO_KM = 0.001;

// Matches CloudRenderEffect.TraceMode.
const int TRACE_CHECKERBOARD = 0;
const int TRACE_FULL = 1;
const int TRACE_PROGRESSIVE = 2;

bool primary_cloud_view() {
	return view_lighting.y > 0.0;
}

int trace_mode() {
	return int(view_lighting.w + 0.5);
}

bool discharge_published() {
	return (int(history_control.w) & 1) != 0;
}

bool wall_beacon_published() {
	return (int(history_control.w) & 2) != 0;
}

bool transient_light_published() {
	return (int(history_control.w) & 3) != 0;
}

bool aurora_published() {
	return (int(history_control.w) & 4) != 0;
}

bool aurora_reset_published() {
	return (int(history_control.w) & 8) != 0;
}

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

float half_pixel_rad(vec2 uv, vec3 origin, vec3 ray, ivec2 size) {
	if (temporal.w > 0.5) { return 0.0; }
	vec2 neighbour = uv + vec2(0.0, 2.0 / float(max(size.y, 1)));
	return length(world_ray(neighbour, world_from_clip, origin) - ray);
}

float scene_distance_km(vec2 uv, vec3 origin, float depth) {
	if (depth <= 0.0) { return SKY_DEPTH_KM; }
	return min(SKY_DEPTH_KM, length(unproject_world(uv, depth, world_from_clip) - origin) * WORLD_TO_KM);
}

// Diagonal phases come first so consecutive frames spread across the 2×2 footprint.
ivec2 checkerboard_offset() {
	const ivec2 offsets[4] = ivec2[4](ivec2(0, 0), ivec2(1, 1), ivec2(1, 0), ivec2(0, 1));
	return offsets[int(temporal.x) & 3];
}

vec2 half_pixel_uv(ivec2 pixel, ivec2 size) {
	return (vec2(min(pixel * 2 + ivec2(1), size - 1)) + 0.5) / vec2(size);
}

float half_pixel_opaque_depth(ivec2 pixel, ivec2 size) {
	ivec2 first = pixel * 2;
	ivec2 last = min(first + ivec2(1), size - 1);
	float depth = opaque_depth(last);
#ifdef CLOUD_MSAA
	// Keep one stable ray for reprojection, but retain background coverage anywhere in its footprint.
	if (depth > 0.0 && first.x < last.x) { depth = min(depth, opaque_depth(ivec2(first.x, last.y))); }
	if (depth > 0.0 && first.y < last.y) { depth = min(depth, opaque_depth(ivec2(last.x, first.y))); }
	if (depth > 0.0 && all(lessThan(first, last))) { depth = min(depth, opaque_depth(first)); }
#endif
	return depth;
}

struct HalfPixelView {
	vec2 uv;
	vec3 origin;
	vec3 ray;
	float opaque;
	float scene_km;
};

HalfPixelView half_pixel_view(ivec2 pixel, ivec2 size) {
	vec2 uv = half_pixel_uv(pixel, size);
	vec3 origin = ray_origin(uv, world_from_clip, eye_m.xyz);
	float opaque = half_pixel_opaque_depth(pixel, size);
	return HalfPixelView(uv, origin, world_ray(uv, world_from_clip, origin), opaque, scene_distance_km(uv, origin, opaque));
}
