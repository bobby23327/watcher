#include "res://world/weather/cloud_rendering/cloud_camera.gdshaderinc"
#include "res://world/weather/cloud_wall_field.gdshaderinc"
#include "res://world/weather/atmosphere/maritime_visibility_math.gdshaderinc"
#include "res://world/weather/aurora_curtain.gdshaderinc"

layout(local_size_x=8, local_size_y=8) in;
layout(set=0, binding=3) uniform sampler2D cloud_color;
layout(set=0, binding=4) uniform sampler2D cloud_blue_noise;
layout(set=0, binding=5, rgba16f) uniform writeonly image2D aurora_output;
layout(set=0, binding=6) uniform sampler2D history_aurora;

const float AURORA_OPAQUE_CLOUD_ALPHA = 0.992;
const float AURORA_MARINE_HAZE_TOP_KM = 0.15;
const float AURORA_MARINE_HAZE_VISIBILITY_KM = 18.0;
const float AURORA_WALL_RANGE_KM = 112.0;
const float AURORA_MIN_AIR_EYE_KM = 0.00001;
const float AURORA_INFINITE_ANCHOR_M = 150000.0;

float aurora_blue_noise(ivec2 pixel) {
	const int side = 32;
	const int tiles_per_row = 8;
	int slice = int(previous_eye_m.w) & 31;
	ivec2 tile = ivec2(slice % tiles_per_row, slice / tiles_per_row) * side;
	float rank = texelFetch(cloud_blue_noise, tile + pixel % side, 0).r;
	return (255.0 * rank + 0.5) / 256.0;
}

bool aurora_phase_workgroup() {
	ivec2 tile = ivec2(gl_WorkGroupID.xy) & ~ivec2(1);
	return all(lessThan(tile + 1, ivec2(gl_NumWorkGroups.xy)));
}

// Phase-grouped 2x2 full-resolution dispatch keeps expensive curtain tracing out of 3/4 reprojection waves.
ivec2 aurora_trace_pixel(bool full_trace) {
	if (full_trace || !aurora_phase_workgroup()) { return ivec2(gl_GlobalInvocationID.xy); }
	ivec2 group = ivec2(gl_WorkGroupID.xy);
	return (group & ~ivec2(1)) * ivec2(gl_WorkGroupSize.xy) + 2 * ivec2(gl_LocalInvocationID.xy) + (group & 1);
}

bool aurora_occluded_by_clouds(ivec2 full_pixel) {
	ivec2 half_size = textureSize(cloud_color, 0);
	ivec2 cell = clamp(full_pixel / 2, ivec2(0), half_size - 1);
	if (texelFetch(cloud_color, cell, 0).a < AURORA_OPAQUE_CLOUD_ALPHA) { return false; }
	ivec2 last = half_size - 1;
	if (texelFetch(cloud_color, max(cell - ivec2(1, 0), ivec2(0)), 0).a < AURORA_OPAQUE_CLOUD_ALPHA) { return false; }
	if (texelFetch(cloud_color, min(cell + ivec2(1, 0), last), 0).a < AURORA_OPAQUE_CLOUD_ALPHA) { return false; }
	if (texelFetch(cloud_color, max(cell - ivec2(0, 1), ivec2(0)), 0).a < AURORA_OPAQUE_CLOUD_ALPHA) { return false; }
	if (texelFetch(cloud_color, min(cell + ivec2(0, 1), last), 0).a < AURORA_OPAQUE_CLOUD_ALPHA) { return false; }
	return true;
}

bool aurora_occluded_by_geometry(ivec2 pixel) {
	if (trace_depth_layout.z <= 0.5) return opaque_depth(pixel) > 0.0;
	int mask = int(opaque_depth(pixel / 2));
	int bit = (pixel.x & 1) + 2 * (pixel.y & 1);
	return (mask & (1 << bit)) != 0;
}

float aurora_horizon_veil(vec3 eye_km, float ray_y, float squall_weight) {
	float altitude_km = eye_km.y - maritime_sea_level_km;
	if (altitude_km < AURORA_MIN_AIR_EYE_KM || maritime_visibility_profile.w <= 0.0) { return 0.0; }
	float tangent_km = sqrt(max(0.0, altitude_km * (2.0 * AURORA_EARTH_RADIUS_KM + altitude_km)));
	float tangent_y = -tangent_km / (AURORA_EARTH_RADIUS_KM + altitude_km);
	float outer = mix(0.016, 0.028, smoothstep(0.0, 1.0, squall_weight));
	return 1.0 - smoothstep(0.0006, outer, abs(ray_y - tangent_y));
}

float aurora_marine_haze_transmission(vec3 eye_km, vec3 ray) {
	float along = (AURORA_EARTH_RADIUS_KM + eye_km.y) * ray.y + dot(eye_km.xz, ray.xz);
	float radial = (eye_km.y - AURORA_MARINE_HAZE_TOP_KM)
			* (2.0 * AURORA_EARTH_RADIUS_KM + eye_km.y + AURORA_MARINE_HAZE_TOP_KM)
			+ dot(eye_km.xz, eye_km.xz);
	float disc = along * along - radial;
	if (disc < 0.0) { return 1.0; }
	float far_root = -along - (along >= 0.0 ? 1.0 : -1.0) * sqrt(disc);
	if (far_root == 0.0) { return 1.0; }
	float near_root = radial / far_root;
	vec2 mist = vec2(min(near_root, far_root), max(near_root, far_root));
	float path_km = max(0.0, min(40.0, mist.y) - max(0.0, mist.x));
	return 1.0 - smoothstep(0.0, AURORA_MARINE_HAZE_VISIBILITY_KM, path_km);
}

float aurora_sky_transmission(vec3 eye_km, vec3 ray) {
	float transmission = 1.0 - aurora_horizon_veil(eye_km, ray.y, squall);
	if (atmosphere_mode == 0 && maritime_visibility_profile.w <= 0.0) {
		transmission *= aurora_marine_haze_transmission(eye_km, ray);
	}
	if (cloud_wall_front.w > 0.0) {
		float optical = maritime_wall_optical_depth(eye_km, ray, vec2(0.0, AURORA_WALL_RANGE_KM),
				maritime_sea_level_km, cloud_wall_front);
		float cover_eye = cloud_wall_cover(eye_km.xz);
		float cover_open = cloud_wall_cover(eye_km.xz + ray.xz * 26.0);
		float local_sky = max(mix(1.0, 0.003, cover_eye), mix(1.0, 0.003, cover_open));
		transmission *= local_sky * exp(-optical);
	}
	return transmission;
}

// 5-tap sharpened Catmull-Rom prevents bilinear softening of vertical rays during camera pans.
vec4 sample_aurora_history(vec2 uv, ivec2 size, float moved_px) {
	if (moved_px < 0.01) { return textureLod(history_aurora, uv, 0.0); }
	vec2 tex_size = vec2(size);
	vec2 inv_size = 1.0 / tex_size;
	vec2 pos = uv * tex_size;
	vec2 center = floor(pos - 0.5) + 0.5;
	vec2 f = pos - center;
	vec2 f2 = f * f;
	vec2 f3 = f2 * f;
	vec2 w0 = f2 - 0.5 * (f3 + f);
	vec2 w1 = 1.5 * f3 - 2.5 * f2 + 1.0;
	vec2 w3 = 0.5 * (f3 - f2);
	vec2 w2 = 1.0 - w0 - w1 - w3;
	vec2 w12 = w1 + w2;
	vec2 lo_uv = inv_size * 0.5;
	vec2 hi_uv = 1.0 - lo_uv;
	vec2 tc0 = clamp((center - 1.0) * inv_size, lo_uv, hi_uv);
	vec2 tc12 = clamp((center + w2 / max(w12, vec2(0.0001))) * inv_size, lo_uv, hi_uv);
	vec2 tc3 = clamp((center + 2.0) * inv_size, lo_uv, hi_uv);
	vec4 s0 = textureLod(history_aurora, vec2(tc12.x, tc0.y), 0.0);
	vec4 s1 = textureLod(history_aurora, vec2(tc0.x, tc12.y), 0.0);
	vec4 s2 = textureLod(history_aurora, vec2(tc12.x, tc12.y), 0.0);
	vec4 s3 = textureLod(history_aurora, vec2(tc3.x, tc12.y), 0.0);
	vec4 s4 = textureLod(history_aurora, vec2(tc12.x, tc3.y), 0.0);
	if (min(min(s0.a, s1.a), min(min(s2.a, s3.a), s4.a)) < 0.94) {
		return textureLod(history_aurora, uv, 0.0);
	}
	float cw0 = w12.x * w0.y;
	float cw1 = w0.x * w12.y;
	float cw2 = w12.x * w12.y;
	float cw3 = w3.x * w12.y;
	float cw4 = w12.x * w3.y;
	vec4 color = (s0 * cw0 + s1 * cw1 + s2 * cw2 + s3 * cw3 + s4 * cw4) / (cw0 + cw1 + cw2 + cw3 + cw4);
	vec3 lo = min(min(s0.rgb, s1.rgb), min(min(s2.rgb, s3.rgb), s4.rgb));
	vec3 hi = max(max(s0.rgb, s1.rgb), max(max(s2.rgb, s3.rgb), s4.rgb));
	return vec4(clamp(color.rgb, lo, hi), color.a);
}

// Pure rotation-only infinite-sky reprojection: zero cloud-wind drift and zero parallax ghosting.
bool reproject_aurora_history(vec3 origin, vec3 ray, vec2 uv, ivec2 size, out vec3 history_rgb, out float moved_px) {
	history_rgb = vec3(0.0);
	moved_px = 0.0;
	vec4 projected = previous_clip_from_world * vec4(origin + ray * AURORA_INFINITE_ANCHOR_M, 1.0);
	if (projected.w <= 0.0) { return false; }
	vec2 prev_uv = projected.xy / projected.w * 0.5 + 0.5;
	if (any(lessThan(prev_uv, vec2(0.0))) || any(greaterThanEqual(prev_uv, vec2(1.0)))) { return false; }
	moved_px = length((prev_uv - uv) * vec2(size));
	if (moved_px > 32.0) { return false; }
	vec4 prev = sample_aurora_history(prev_uv, size, moved_px);
	if (prev.a < 0.94) { return false; }
	history_rgb = prev.rgb;
	return true;
}

void main() {
	bool full_trace = aurora_reset_published();
	ivec2 pixel = aurora_trace_pixel(full_trace);
	ivec2 size = imageSize(aurora_output);
	if (any(greaterThanEqual(pixel, size))) { return; }
	if (aurora_params.x <= 0.001) {
		imageStore(aurora_output, pixel, vec4(0.0));
		return;
	}
	// Only reject a pixel when all of its depth samples are solid geometry.
	// Skip cloud early-out during progressive resets so stale cloud alpha from the previous view never masks new sky.
	if (aurora_occluded_by_geometry(pixel) || (!full_trace && trace_mode() == TRACE_CHECKERBOARD && aurora_occluded_by_clouds(pixel))) {
		imageStore(aurora_output, pixel, vec4(0.0));
		return;
	}
	vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
	vec3 origin = ray_origin(uv, world_from_clip, eye_m.xyz);
	vec3 ray = world_ray(uv, world_from_clip, origin);
	if (ray.y <= AURORA_MIN_RAY_Y) {
		imageStore(aurora_output, pixel, vec4(0.0));
		return;
	}
	bool phase_pixel = full_trace || all(equal(pixel & 1, checkerboard_offset()));
	vec3 prev_rgb;
	float moved_px;
	bool has_history = !full_trace && reproject_aurora_history(origin, ray, uv, size, prev_rgb, moved_px);
	if (!phase_pixel && has_history) {
		imageStore(aurora_output, pixel, vec4(prev_rgb, 1.0));
		return;
	}
	float noise = aurora_blue_noise(pixel);
	vec3 fresh = eval_aurora_full(ray, noise);
	if (any(notEqual(fresh, vec3(0.0)))) {
		fresh *= aurora_sky_transmission(origin * WORLD_TO_KM, ray);
	}
	if (has_history) {
		// Analytical erf integration keeps single-frame noise low, so a firmer blend preserves crisp dynamic waves.
		float blend = clamp(0.36 + 0.06 * moved_px, 0.36, 0.72);
		fresh = mix(prev_rgb, fresh, blend);
	}
	imageStore(aurora_output, pixel, vec4(fresh, 1.0));
}
