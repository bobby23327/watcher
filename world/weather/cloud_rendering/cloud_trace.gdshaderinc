#define CLOUD_COMPUTE
const float PI = 3.14159265359;
const float TAU = 6.28318530718;

#include "res://world/weather/cloud_rendering/cloud_camera.gdshaderinc"
#include "res://world/weather/cloud_rendering/cloud_history.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"

uniform sampler2D cloud_blue_noise;

float cloud_jitter;
float cloud_pixel_rad = -1.0;
vec2 trace_uv;
float front_km = CLOUD_VISIBLE_KM;
float front_cell = 0.0;
float deck_moment_km = 0.0;
float deck_moment_weight = 0.0;
float rain_end_km = 0.0;
const float VISIBLE_CLOUD_ALPHA = 0.002;
const float DECK_DEPTH_FRONT_OPACITY = 0.65;

void record_cloud_depth(float distance_km, float opacity, float cell) {
	if (opacity > VISIBLE_CLOUD_ALPHA && distance_km < front_km) {
		front_km = distance_km;
		front_cell = cell;
	}
}

void record_deck_depth(float distance_km, float visible_weight) {
	if (visible_weight <= 0.0) { return; }
	// Front-weighted optical depth keeps reprojection anchors continuous across jittered cloud rims.
	float weight = min(visible_weight, max(0.0, DECK_DEPTH_FRONT_OPACITY - deck_moment_weight));
	deck_moment_km += distance_km * weight;
	deck_moment_weight += weight;
}

void record_rain_end(float distance_km, float opacity) {
	if (opacity > 0.0) { rain_end_km = max(rain_end_km, distance_km); }
}

bool trace_discharge = false;
bool trace_wall_beacon = false;

void prepare_cloud_pixel_radius(vec3 ray) {
	if (cloud_pixel_rad >= 0.0) { return; }
	cloud_pixel_rad = half_pixel_rad(trace_uv, eye_m.xyz, ray, ivec2(trace_depth_layout.xy));
}

#include "res://world/weather/maritime_sky.gdshaderinc"
#include "res://world/weather/solar_cloud_projection.gdshaderinc"

layout(local_size_x=8, local_size_y=8) in;
layout(set=0, binding=3) uniform sampler2D history_color;
layout(set=0, binding=5, rgba16f) uniform writeonly image2D cloud_color;
layout(set=0, binding=9, rgba16f) uniform writeonly image2D cloud_discharge;
#ifdef CLOUD_COMPACT_HISTORY
layout(set=0, binding=6, r32ui) uniform writeonly uimage2D cloud_geometry;
layout(set=0, binding=8, r16f) uniform writeonly image2D cloud_shafts_image;
#else
layout(set=0, binding=6, rgba16f) uniform writeonly image2D cloud_geometry;
#endif

const int SHAFT_STEPS = 8;
const float SHAFT_RANGE_KM = 2.5;
const float SHAFT_MEDIUM_TOP_KM = 0.24;

float shaft_sample(vec3 p, CloudCascadeProjection near_projection, CloudCascadeProjection far_projection) {
	vec3 surface = p / KM_PER_METRE;
	float beam = cloud_wall_front.w > 0.0 ? wall_beam_transmission(surface, solar_direction) : 1.0;
	if (beam <= 0.0) { return 0.0; }
	vec2 light = daylight_cached_cloud_and_rain(surface, near_projection, far_projection).xy;
	return (light.x * beam) * light.y * exp(-p.y * 13.0);
}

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
	// Keep each endpoint's projection fixed over the ray and preserve the atlas coordinate arithmetic at each tap.
	CloudCascadeProjection near_projection = near_cloud_projection(solar_direction);
	CloudCascadeProjection far_projection = far_cloud_projection(solar_direction);
	float step_km = (end - start) / float(SHAFT_STEPS);
	float integral = 0.0;
	for (int i = 0; i < SHAFT_STEPS; i++) {
		vec3 p = eye + ray * (start + (float(i) + cloud_jitter) * step_km);
		integral += shaft_sample(p, near_projection, far_projection);
	}
	float phase = cloud_hg(dot(ray, solar_direction), 0.63);
	float horizon = smoothstep(0.015, 0.14, solar_direction.y);
	return 0.035 * horizon * min(phase, 7.0) * integral * step_km;
}

// Keep strong temporal convergence at rest and moderate adaptation during camera motion.
const float FRESH_WEIGHT = 0.14;
const float FRESH_WEIGHT_PER_MOVED_PIXEL = 0.05;
const float MAX_FRESH_WEIGHT = 0.50;
const float CLIP_DEVIATIONS = 1.25;
const float MIN_CLIP_EXTENT = 0.0015;
const int MIN_CLIP_NEIGHBOURS = 4;
const float MIN_HISTORY_COVERAGE = 0.5;
const float HISTORY_FRONT_MIN_TOLERANCE_KM = 0.08;
const float HISTORY_FRONT_MAX_TOLERANCE_KM = 0.35;
const float HISTORY_FRONT_RELATIVE_TOLERANCE = 0.055;
const int GROUP_INVOCATIONS = 64;

shared vec4 fresh_samples[GROUP_INVOCATIONS];
shared bool fresh_valid[GROUP_INVOCATIONS];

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
	if (packed_age >= 8.0) { return history_control.xy; }
	return packed_age >= 4.0 ? flow_km.zw : flow_km.xy;
}

ivec2 history_pixel(vec2 uv, ivec2 size) {
	ivec2 point = ivec2(floor((uv * vec2(size) - 0.5) * 0.5));
	return clamp(point, ivec2(0), textureSize(history_geometry, 0) - 1);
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

void pending_pixel(float age, out vec4 color, out vec4 geometry) {
	color = vec4(0.0);
	geometry = vec4(SKY_DEPTH_KM, SKY_DEPTH_KM, age, 0.0);
}

bool reuse_cloud(ivec2 pixel, ivec2 size, HalfPixelView view, out vec4 color, out vec4 result) {
	ivec2 old_pixel;
	vec3 geometry;
	if (!history_anchor(pixel, size, view.origin, view.ray, old_pixel, geometry)) { return false; }
	if (pending_history(geometry.z)) {
		// A pixel left untraced by a reset waits at most one checkerboard cycle for its phase.
		pending_pixel(geometry.z + 1.0, color, result);
		return geometry.z + 1.0 < 0.0;
	}
	// Every pixel is traced once per checkerboard cycle, so an older sample means a missed refresh.
	if (mod(geometry.z, HISTORY_AGES_PER_CATEGORY) >= HISTORY_AGES_PER_CATEGORY - 1.0 || !same_opaque_depth(view.scene_km, geometry.y)) { return false; }
	color = texelFetch(history_color, old_pixel, 0);
	bool rain = rain_history(geometry.z);
	if (color.a > VISIBLE_CLOUD_ALPHA || rain) {
		geometry.x = reproject_cloud_depth(geometry, half_pixel_uv(old_pixel, size), view.origin, view.ray);
		float limit = rain ? max(view.scene_km, half_distance_km(view.scene_km)) : view.scene_km;
		if (geometry.x > limit) { return false; }
	}
	geometry.y = view.scene_km;
	geometry.z += 1.0;
	result = vec4(geometry, reproject_shafts(view.origin, view.ray, view.scene_km, size));
	return true;
}

bool phase_workgroup() {
	ivec2 tile = ivec2(gl_WorkGroupID.xy) & ~ivec2(1);
	return all(lessThan(tile + 1, ivec2(gl_NumWorkGroups.xy)));
}

ivec2 trace_pixel(bool tiled) {
	// Full retraces and the partial edge groups use consecutive pixels to retain locality.
	if (!tiled) { return ivec2(gl_GlobalInvocationID.xy); }
	// One checkerboard phase per workgroup keeps the expensive marcher out of history-only waves.
	ivec2 group = ivec2(gl_WorkGroupID.xy);
	return (group & ~ivec2(1)) * ivec2(gl_WorkGroupSize.xy) + 2 * ivec2(gl_LocalInvocationID.xy) + (group & 1);
}

void store_history(ivec2 pixel, vec4 color, vec4 geometry) {
	imageStore(cloud_color, pixel, color);
#ifdef CLOUD_COMPACT_HISTORY
	imageStore(cloud_geometry, pixel, uvec4(encode_geometry(geometry.xyz), 0u, 0u, 0u));
	if (shaft_history_available(CURRENT_SHAFTS)) { imageStore(cloud_shafts_image, pixel, vec4(geometry.w)); }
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

void trace_cloud(ivec2 pixel, HalfPixelView view, bool discharge, out vec4 color, out vec4 geometry) {
	front_km = CLOUD_VISIBLE_KM;
	front_cell = 0.0;
	deck_moment_km = 0.0;
	deck_moment_weight = 0.0;
	rain_end_km = 0.0;
	trace_discharge = discharge && discharge_published();
	trace_wall_beacon = discharge && wall_beacon_published();
	float limit_km = min(view.scene_km, CLOUD_VISIBLE_KM);
	cloud_jitter = jitter_sample(pixel);
	trace_uv = view.uv;
	vec3 eye = view.origin * WORLD_TO_KM;
	color = sky_cloud_layers(eye, view.ray, vec2(pixel), limit_km, view.opaque <= 0.0);
	if (deck_moment_weight > VISIBLE_CLOUD_ALPHA) {
		float deck_km = deck_moment_km / deck_moment_weight;
		if (deck_km < front_km) {
			front_km = deck_km;
			front_cell = 0.0;
		}
	}
	float depth_km = front_km;
	float age = HISTORY_AGES_PER_CATEGORY * front_cell;
	if (rain_end_km > 0.0) {
		// The integration endpoint replaces the front in history. The fresh optical moment
		// still supplies the point on the lighthouse beam before the rain enters history.
		if (!wall_history(age) && color.a > VISIBLE_CLOUD_ALPHA && front_km < min(view.scene_km, view_lighting.z)) {
			vec3 point = view.origin + view.ray * (front_km / WORLD_TO_KM);
			color.rgb += beacon_radiance.rgb * (2.0 * color.a * beacon_irradiance(point, beacon_lens, beacon_axis, false));
		}
		depth_km = rain_end_km;
		age = RAIN_HISTORY_AGE_BASE;
	}
	geometry = vec4(depth_km, view.scene_km, age, cloud_shafts(eye, view.ray, limit_km));
}

// Luma and chroma separate, so the clip box stays tight around grey cloud bodies.
vec4 to_ycocg(vec4 color) {
	return vec4(dot(color.rgb, vec3(0.25, 0.5, 0.25)), dot(color.rgb, vec3(0.5, 0.0, -0.5)),
		dot(color.rgb, vec3(-0.25, 0.5, -0.25)), color.a);
}

vec4 from_ycocg(vec4 color) {
	return vec4(color.x + color.y - color.z, color.x + color.z, color.x - color.y - color.z, color.w);
}

int group_slot(ivec2 local) {
	return local.y * int(gl_WorkGroupSize.x) + local.x;
}

void share_fresh_sample(bool fresh, vec4 color) {
	int slot = group_slot(ivec2(gl_LocalInvocationID.xy));
	if (fresh) { fresh_samples[slot] = to_ycocg(color); }
	fresh_valid[slot] = fresh;
}

// Fresh samples lie two half pixels apart: adjacent invocations in a phase workgroup,
// every second invocation in an edge group.
bool fresh_neighbourhood(out vec4 mean, out vec4 deviation) {
	ivec2 local = ivec2(gl_LocalInvocationID.xy);
	ivec2 side = ivec2(gl_WorkGroupSize.xy);
	int stride = phase_workgroup() ? 1 : 2;
	vec4 sum = vec4(0.0), squares = vec4(0.0);
	int count = 0;
	for (int i = 0; i < 9; i++) {
		ivec2 neighbour = local + stride * (ivec2(i % 3, i / 3) - 1);
		if (any(lessThan(neighbour, ivec2(0))) || any(greaterThanEqual(neighbour, side))) { continue; }
		int slot = group_slot(neighbour);
		if (!fresh_valid[slot]) { continue; }
		sum += fresh_samples[slot];
		squares += fresh_samples[slot] * fresh_samples[slot];
		count++;
	}
	mean = sum / float(max(count, 1));
	deviation = sqrt(max(squares / float(max(count, 1)) - mean * mean, vec4(0.0)));
	return count >= MIN_CLIP_NEIGHBOURS;
}

vec4 clip_history(vec4 history, vec4 mean, vec4 deviation) {
	vec4 offset = to_ycocg(history) - mean;
	vec4 extent = max(CLIP_DEVIATIONS * deviation, vec4(MIN_CLIP_EXTENT));
	vec4 units = abs(offset / extent);
	float reach = max(max(units.x, units.y), max(units.z, units.w));
	return reach > 1.0 ? from_ycocg(mean + offset / reach) : history;
}

bool read_valid_history(ivec2 tap, float scene_km, float expected_front, float tolerance, float category, out vec4 radiance) {
	vec3 old = read_geometry(tap);
	if (pending_history(old.z) || !same_opaque_depth(scene_km, old.y)) { return false; }
	if (floor(old.z / HISTORY_AGES_PER_CATEGORY) != category || abs(old.x - expected_front) > tolerance) { return false; }
	radiance = texelFetch(history_color, tap, 0);
	return radiance.a > VISIBLE_CLOUD_ALPHA;
}

vec4 catmull_rom_delta(float f, vec4 cm1, vec4 c0, vec4 c1, vec4 cp2) {
	return (f * (1.0 - f)) * ((1.0 - f) * (c0 - 0.5 * (cm1 + c1)) + f * (c1 - 0.5 * (c0 + cp2)));
}

vec4 sharpen_history_cubic(vec4 bilinear, vec4 corners[4], ivec2 base, vec2 fraction, ivec2 last,
		float scene_km, float expected_front, float tolerance, float category, vec4 box_min, vec4 box_max) {
	const float axis_epsilon = 0.01;
	vec4 refined = bilinear;
	int row = clamp(base.y + (fraction.y < 0.5 ? 0 : 1), 0, last.y);
	int col = clamp(base.x + (fraction.x < 0.5 ? 0 : 1), 0, last.x);
	vec4 a, b;
	if (fraction.x > axis_epsilon && fraction.x < 1.0 - axis_epsilon
			&& read_valid_history(clamp(ivec2(base.x - 1, row), ivec2(0), last), scene_km, expected_front, tolerance, category, a)
			&& read_valid_history(clamp(ivec2(base.x + 2, row), ivec2(0), last), scene_km, expected_front, tolerance, category, b)) {
		vec4 c0 = fraction.y < 0.5 ? corners[0] : corners[2];
		vec4 c1 = fraction.y < 0.5 ? corners[1] : corners[3];
		refined += catmull_rom_delta(fraction.x, a, c0, c1, b);
	}
	if (fraction.y > axis_epsilon && fraction.y < 1.0 - axis_epsilon
			&& read_valid_history(clamp(ivec2(col, base.y - 1), ivec2(0), last), scene_km, expected_front, tolerance, category, a)
			&& read_valid_history(clamp(ivec2(col, base.y + 2), ivec2(0), last), scene_km, expected_front, tolerance, category, b)) {
		vec4 c0 = fraction.x < 0.5 ? corners[0] : corners[1];
		vec4 c1 = fraction.x < 0.5 ? corners[2] : corners[3];
		refined += catmull_rom_delta(fraction.y, a, c0, c1, b);
	}
	return clamp(refined, box_min, box_max);
}

bool sample_history(vec2 old_uv, ivec2 size, float scene_km, float expected_front, float packed_age, out vec4 color) {
	vec2 texel = (old_uv * vec2(size) - 1.5) * 0.5;
	ivec2 base = ivec2(floor(texel));
	vec2 fraction = texel - vec2(base);
	ivec2 last = textureSize(history_geometry, 0) - 1;
	float tolerance = clamp(expected_front * HISTORY_FRONT_RELATIVE_TOLERANCE,
			HISTORY_FRONT_MIN_TOLERANCE_KM, HISTORY_FRONT_MAX_TOLERANCE_KM);
	float category = floor(packed_age / HISTORY_AGES_PER_CATEGORY);
	color = vec4(0.0);
	float total = 0.0;
	int valid_corners = 0;
	vec4 corners[4];
	vec4 box_min = vec4(1e20), box_max = vec4(-1e20);
	for (int i = 0; i < 4; i++) {
		ivec2 corner = ivec2(i & 1, i >> 1);
		ivec2 tap = clamp(base + corner, ivec2(0), last);
		vec2 axis = mix(1.0 - fraction, fraction, vec2(corner));
		float weight = axis.x * axis.y;
		vec4 radiance;
		if (weight <= 0.0 || !read_valid_history(tap, scene_km, expected_front, tolerance, category, radiance)) { continue; }
		corners[i] = radiance;
		box_min = min(box_min, radiance);
		box_max = max(box_max, radiance);
		valid_corners++;
		color += weight * radiance;
		total += weight;
	}
	color /= max(total, 0.00001);
	if (valid_corners == 4 && scene_km >= CLOUD_VISIBLE_KM) {
		color = sharpen_history_cubic(color, corners, base, fraction, last,
				scene_km, expected_front, tolerance, category, box_min, box_max);
	}
	return total >= MIN_HISTORY_COVERAGE;
}

vec4 accumulate_fringe_miss(ivec2 pixel, ivec2 size, HalfPixelView view, vec4 fresh,
		vec4 mean, vec4 deviation, inout vec4 geometry) {
	if (mean.w <= VISIBLE_CLOUD_ALPHA) { return fresh; }
	ivec2 old_pixel;
	vec3 old_geom;
	if (!history_anchor(pixel, size, view.origin, view.ray, old_pixel, old_geom)) { return fresh; }
	if (pending_history(old_geom.z) || rain_history(old_geom.z) || !same_opaque_depth(view.scene_km, old_geom.y)) {
		return fresh;
	}
	vec4 history = texelFetch(history_color, old_pixel, 0);
	if (history.a <= VISIBLE_CLOUD_ALPHA) { return fresh; }
	vec2 old_uv = half_pixel_uv(old_pixel, size);
	float old_front = reproject_cloud_depth(old_geom, old_uv, view.origin, view.ray);
	if (old_front >= CLOUD_VISIBLE_KM || old_front > view.scene_km) { return fresh; }
	float moved_half_pixels = 0.5 * length((old_uv - view.uv) * vec2(size));
	float weight = min(FRESH_WEIGHT + FRESH_WEIGHT_PER_MOVED_PIXEL * moved_half_pixels, MAX_FRESH_WEIGHT);
	vec4 blended = mix(clip_history(history, mean, deviation), fresh, weight);
	if (blended.a > VISIBLE_CLOUD_ALPHA) {
		geometry.x = old_front;
		geometry.z = floor(old_geom.z / HISTORY_AGES_PER_CATEGORY) * HISTORY_AGES_PER_CATEGORY;
	}
	return blended;
}

vec4 accumulate_fresh(ivec2 pixel, ivec2 size, HalfPixelView view, vec4 fresh, inout vec4 geometry) {
	// An integrated rain endpoint cannot prove that the contributing cloud front survived.
	if (rain_history(geometry.z)) { return fresh; }
	vec4 mean, deviation, history;
	if (!fresh_neighbourhood(mean, deviation)) { return fresh; }
	if (fresh.a <= VISIBLE_CLOUD_ALPHA || geometry.x >= CLOUD_VISIBLE_KM) {
		// Smooth jittered misses on thin cloud fringes instead of wiping history to zero.
		return accumulate_fringe_miss(pixel, size, view, fresh, mean, deviation, geometry);
	}
	vec3 anchor = view.origin + view.ray * (geometry.x / WORLD_TO_KM);
	anchor.xz -= flow_at(geometry.z) / WORLD_TO_KM;
	vec2 old_uv = previous_uv(anchor, vec2(0.0));
	if (!in_history(old_uv)) { return fresh; }
	vec3 old_origin = ray_origin(old_uv, previous_world_from_clip, previous_eye_m.xyz);
	float old_front = length(anchor - old_origin) * WORLD_TO_KM;
	if (!sample_history(old_uv, size, view.scene_km, old_front, geometry.z, history)) { return fresh; }
	float moved_half_pixels = 0.5 * length((old_uv - view.uv) * vec2(size));
	float weight = min(FRESH_WEIGHT + FRESH_WEIGHT_PER_MOVED_PIXEL * moved_half_pixels, MAX_FRESH_WEIGHT);
	return mix(clip_history(history, mean, deviation), fresh, weight);
}

bool accumulates_fresh(int mode, bool tiled, ivec2 phase) {
	if (mode != TRACE_CHECKERBOARD || history_control.z <= 0.5) { return false; }
	// Tiled groups have a single phase. Edge groups must still publish validity for every lane.
	return !tiled || all(equal(ivec2(gl_WorkGroupID.xy) & 1, phase));
}

void store_discharge(ivec2 pixel) {
	imageStore(cloud_discharge, pixel, vec4(discharge_light, 1.0));
}

void sample_trace_pixel(ivec2 pixel, ivec2 size, int mode, bool phase_pixel,
		out HalfPixelView view, out vec4 color, out vec4 geometry) {
	if (mode == TRACE_PROGRESSIVE && !phase_pixel) {
		pending_pixel(PENDING_HISTORY_AGE, color, geometry);
		return;
	}
	view = half_pixel_view(pixel, size);
	if (phase_pixel || !reuse_cloud(pixel, size, view, color, geometry)) {
		trace_cloud(pixel, view, phase_pixel, color, geometry);
	}
}

void main() {
	int mode = trace_mode();
	bool full_trace = mode == TRACE_FULL;
	bool tiled = !full_trace && phase_workgroup();
	ivec2 phase = checkerboard_offset();
	ivec2 pixel = trace_pixel(tiled);
	bool inside = all(lessThan(pixel, imageSize(cloud_color)));
	bool phase_pixel = full_trace || all(equal(pixel & 1, phase));
	ivec2 size = ivec2(trace_depth_layout.xy);
	HalfPixelView view;
	vec4 color = vec4(0.0), geometry = vec4(0.0);
	if (inside) { sample_trace_pixel(pixel, size, mode, phase_pixel, view, color, geometry); }
	if (accumulates_fresh(mode, tiled, phase)) {
		share_fresh_sample(inside && phase_pixel, color);
		barrier();
		if (inside && phase_pixel) { color = accumulate_fresh(pixel, size, view, color, geometry); }
	}
	if (!inside) { return; }
	store_history(pixel, color, geometry);
	if (phase_pixel && transient_light_published()) { store_discharge(pixel); }
}
