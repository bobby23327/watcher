#define CLOUD_COMPUTE
const float PI = 3.14159265359;
const float TAU = 6.28318530718;

#include "res://world/weather/cloud_rendering/cloud_camera.gdshaderinc"
#include "res://world/weather/cloud_rendering/cloud_history.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"

uniform sampler2D cloud_blue_noise;

float cloud_jitter;
float front_km = CLOUD_VISIBLE_KM;
float front_cell = 0.0;
float rain_end_km = 0.0;

void record_cloud_depth(float distance_km, float opacity, float cell) {
	if (opacity > 0.002 && distance_km < front_km) {
		front_km = distance_km;
		front_cell = cell;
	}
}

void record_rain_end(float distance_km, float opacity) {
	if (opacity > 0.0) { rain_end_km = max(rain_end_km, distance_km); }
}

#include "res://world/weather/maritime_sky.gdshaderinc"
#include "res://world/weather/solar_cloud_projection.gdshaderinc"

layout(local_size_x=8, local_size_y=8) in;
layout(set=0, binding=3) uniform sampler2D history_color;
layout(set=0, binding=5, rgba16f) uniform writeonly image2D cloud_color;
#ifdef CLOUD_COMPACT_HISTORY
layout(set=0, binding=6, r32ui) uniform writeonly uimage2D cloud_geometry;
layout(set=0, binding=8, r16f) uniform writeonly image2D cloud_shafts_image;
#else
layout(set=0, binding=6, rgba16f) uniform writeonly image2D cloud_geometry;
#endif

const int SHAFT_STEPS = 8;
const float SHAFT_RANGE_KM = 2.5;
const float SHAFT_MEDIUM_TOP_KM = 0.24;

float cloud_shafts(vec3 eye, vec3 ray, float limit_km) {
	if (sea_cloud_active <= 0.0 || view_lighting.y <= 0.0 || solar_direction.y <= 0.015 || eye.y < 0.0) {
		return 0.0;
	}
	float start = 0.0;
	float end = min(limit_km, SHAFT_RANGE_KM);
	if (abs(ray.y) > 0.0001) {
		vec2 span = vec2(-eye.y, SHAFT_MEDIUM_TOP_KM - eye.y) / ray.y;
		start = max(0.0, min(span.x, span.y));
		end = min(end, max(span.x, span.y));
	} else if (eye.y >= SHAFT_MEDIUM_TOP_KM) { return 0.0; }
	if (end <= start) { return 0.0; }
	float step_km = (end - start) / float(SHAFT_STEPS);
	float integral = 0.0;
	for (int i = 0; i < SHAFT_STEPS; i++) {
		vec3 p = eye + ray * (start + (float(i) + cloud_jitter) * step_km);
		vec2 light = solar_cloud_transmission_and_coverage(p / KM_PER_METRE, solar_direction);
		integral += light.x * light.y * exp(-p.y * 13.0);
	}
	float phase = cloud_hg(dot(ray, solar_direction), 0.63);
	float horizon = smoothstep(0.015, 0.14, solar_direction.y);
	return 0.035 * horizon * min(phase, 7.0) * integral * step_km;
}

vec2 previous_uv(vec3 position_m, vec2 delta_km) {
	position_m.xz -= delta_km / WORLD_TO_KM;
	vec4 projected = previous_clip_from_world * vec4(position_m, 1.0);
	return projected.w > 0.0 ? projected.xy / projected.w * 0.5 + 0.5 : vec2(-1.0);
}

bool in_history(vec2 uv) {
	return all(greaterThanEqual(uv, vec2(0.0))) && all(lessThan(uv, vec2(1.0)));
}

vec2 flow_at(float packed_age) {
	if (rain_history(packed_age)) { return vec2(0.0); }
	if (packed_age >= 8.0) { return eye_m.w * cloud_wall_front.xy; }
	return packed_age >= 4.0 ? flow_km.zw : flow_km.xy;
}

ivec2 history_pixel(vec2 uv, ivec2 size) {
	ivec2 point = ivec2(floor((uv * vec2(size) - 0.5) * 0.5));
	return clamp(point, ivec2(0), textureSize(history_geometry, 0) - 1);
}

vec2 trace_uv(ivec2 pixel, ivec2 size) {
	return (vec2(min(pixel * 2 + ivec2(1), size - 1)) + 0.5) / vec2(size);
}

float trace_opaque_depth(ivec2 first, ivec2 last) {
	float depth = opaque_depth(last);
#ifdef CLOUD_MSAA
	// Keep one stable ray for reprojection, but retain background coverage anywhere in its footprint.
	if (depth > 0.0 && first.x < last.x) { depth = min(depth, opaque_depth(ivec2(first.x, last.y))); }
	if (depth > 0.0 && first.y < last.y) { depth = min(depth, opaque_depth(ivec2(last.x, first.y))); }
	if (depth > 0.0 && all(lessThan(first, last))) { depth = min(depth, opaque_depth(first)); }
#endif
	return depth;
}

float reproject_shafts(vec3 origin, vec3 ray, float scene_km, ivec2 size) {
	if (sea_cloud_active <= 0.0 || view_lighting.y <= 0.0) { return 0.0; }
	float anchor = 0.45 * min(scene_km, SHAFT_RANGE_KM);
	vec2 uv = previous_uv(origin + ray * (anchor / WORLD_TO_KM), vec2(0.0));
	if (!in_history(uv)) { return 0.0; }
	ivec2 pixel = history_pixel(uv, size);
	return same_opaque_depth(scene_km, read_geometry(pixel).y) ? read_shafts(pixel) : 0.0;
}

bool history_anchor(ivec2 pixel, ivec2 size, vec3 origin, vec3 ray, out ivec2 old_pixel, out vec3 geometry) {
	geometry = read_geometry(pixel);
	vec2 old_uv = previous_uv(origin + ray * (history_anchor_km(geometry) / WORLD_TO_KM), flow_at(geometry.z));
	if (!in_history(old_uv)) { return false; }
	old_pixel = history_pixel(old_uv, size);
	if (all(equal(old_pixel, pixel))) { return true; }
	geometry = read_geometry(old_pixel);
	old_uv = previous_uv(origin + ray * (history_anchor_km(geometry) / WORLD_TO_KM), flow_at(geometry.z));
	if (!in_history(old_uv)) { return false; }
	ivec2 refined_pixel = history_pixel(old_uv, size);
	if (any(notEqual(refined_pixel, old_pixel))) {
		geometry = read_geometry(refined_pixel);
		old_pixel = refined_pixel;
	}
	return true;
}

float reproject_cloud_depth(vec3 geometry, vec2 old_uv, vec3 origin, vec3 ray) {
	vec3 old_origin = ray_origin(old_uv, previous_world_from_clip, previous_eye_m.xyz);
	vec3 old_ray = world_ray(old_uv, previous_world_from_clip, old_origin);
	vec3 point = old_origin + old_ray * (history_anchor_km(geometry) / WORLD_TO_KM);
	point.xz += flow_at(geometry.z) / WORLD_TO_KM;
	return max(0.0, dot(point - origin, ray) * WORLD_TO_KM);
}

bool reuse_cloud(ivec2 pixel, ivec2 size, vec3 origin, vec3 ray, float scene_km, out vec4 color, out vec4 result) {
	ivec2 old_pixel;
	vec3 geometry;
	if (!history_anchor(pixel, size, origin, ray, old_pixel, geometry)) { return false; }
	if (mod(geometry.z, 4.0) >= 3.0 || !same_opaque_depth(scene_km, geometry.y)) { return false; }
	color = texelFetch(history_color, old_pixel, 0);
	bool rain = rain_history(geometry.z);
	if (color.a > 0.002 || rain) {
		geometry.x = reproject_cloud_depth(geometry, trace_uv(old_pixel, size), origin, ray);
		float limit = rain ? max(scene_km, half_distance_km(scene_km)) : scene_km;
		if (geometry.x > limit) { return false; }
	}
	geometry.y = scene_km;
	geometry.z += 1.0;
	result = vec4(geometry, reproject_shafts(origin, ray, scene_km, size));
	return true;
}

ivec2 trace_pixel(bool full_trace) {
	// Full retraces use consecutive pixels to retain locality.
	if (full_trace) { return ivec2(gl_GlobalInvocationID.xy); }
	// One checkerboard phase per workgroup keeps the expensive marcher out of history-only waves.
	ivec2 group = ivec2(gl_WorkGroupID.xy);
	ivec2 tile = group & ~ivec2(1);
	if (any(greaterThanEqual(tile + 1, ivec2(gl_NumWorkGroups.xy)))) {
		return ivec2(gl_GlobalInvocationID.xy);
	}
	return tile * ivec2(gl_WorkGroupSize.xy) + 2 * ivec2(gl_LocalInvocationID.xy) + (group & 1);
}

void store_history(ivec2 pixel, vec4 color, vec4 geometry) {
	imageStore(cloud_color, pixel, color);
#ifdef CLOUD_COMPACT_HISTORY
	imageStore(cloud_geometry, pixel, uvec4(encode_geometry(geometry.xyz), 0u, 0u, 0u));
	if (view_lighting.y > 0.0) { imageStore(cloud_shafts_image, pixel, vec4(geometry.w)); }
#else
	if (rain_history(geometry.z)) { geometry.x = conservative_half_distance_km(geometry.x); }
	imageStore(cloud_geometry, pixel, geometry);
#endif
}

float jitter_sample(ivec2 pixel) {
	if (temporal.z > 0.5) {
		const int side = 32;
		const int tiles_per_row = 8;
		int slice = int(temporal.y);
		ivec2 tile = ivec2(slice % tiles_per_row, slice / tiles_per_row) * side;
		float rank = texelFetch(cloud_blue_noise, tile + pixel % side, 0).r;
		return (255.0 * rank + 0.5) / 256.0;
	}
	float noise = fract(52.9829189 * fract(dot(vec2(pixel), vec2(0.06711056, 0.00583715))));
	float time_slice = mod(floor(cloud_clock * 16.0), 1024.0);
	return fract(noise + time_slice * 0.61803398875);
}

void trace_cloud(ivec2 pixel, vec3 origin, vec3 ray, float opaque, float scene_km) {
	float limit_km = min(scene_km, CLOUD_VISIBLE_KM);
	cloud_jitter = jitter_sample(pixel);
	vec3 eye = origin * WORLD_TO_KM;
	vec4 color = sky_cloud_layers(eye, ray, vec2(pixel), limit_km, opaque <= 0.0);
	float depth_km = front_km;
	float age = 4.0 * front_cell;
	if (rain_end_km > 0.0) {
		// The integration endpoint replaces the front in history. The fresh optical moment
		// still supplies the point on the lighthouse beam before the rain enters history.
		if (color.a > 0.002 && front_km < min(scene_km, view_lighting.z)) {
			vec3 point = origin + ray * (front_km / WORLD_TO_KM);
			color.rgb += beacon_radiance.rgb * (2.0 * color.a * beacon_irradiance(point, beacon_lens, beacon_axis, false));
		}
		depth_km = rain_end_km;
		age = RAIN_HISTORY_AGE_BASE;
	}
	store_history(pixel, color, vec4(depth_km, scene_km, age, cloud_shafts(eye, ray, limit_km)));
}

void main() {
	// The view-wide flag lets both modes share a driver pipeline.
	bool full_trace = view_lighting.w > 0.5;
	ivec2 pixel = trace_pixel(full_trace);
	if (any(greaterThanEqual(pixel, imageSize(cloud_color)))) { return; }
	ivec2 size = scene_size();
	vec2 uv = trace_uv(pixel, size);
	vec3 origin = ray_origin(uv, world_from_clip, eye_m.xyz);
	vec3 ray = world_ray(uv, world_from_clip, origin);
	float opaque = trace_opaque_depth(pixel * 2, min(pixel * 2 + ivec2(1), size - 1));
	float scene_km = scene_distance_km(uv, origin, opaque);
	int phase = (pixel.x & 1) + 2 * (pixel.y & 1);
	vec4 color, geometry;
	if (!full_trace && phase != int(temporal.x) && reuse_cloud(pixel, size, origin, ray, scene_km, color, geometry)) {
		store_history(pixel, color, geometry);
	} else {
		trace_cloud(pixel, origin, ray, opaque, scene_km);
	}
}
