shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/maritime_cloud_density.gdshaderinc"
#include "res://world/weather/supercell.gdshaderinc"

uniform vec3 sun_direction = vec3(0.0, 1.0, 0.0);
uniform float shadow_domain_m;
uniform vec2 shadow_center_xz;
uniform float shadow_plane_y_m = 0.0;
const float OPAQUE_OPTICAL_DEPTH = 7.0;

float cloud_band_transmission(vec3 origin_km, vec2 drift, vec2 span, float range_km, float target_step_km, vec2 step_limits) {
	if (span.y <= span.x) { return 1.0; }
	float length_km = span.y - span.x;
	int samples = int(clamp(ceil(length_km / target_step_km), step_limits.x, step_limits.y));
	float stretch = max(0.0, 1.0 - target_step_km * float(samples) / length_km);
	float optical_depth = 0.0;
	for (int i = 0; i < samples; i++) {
		vec2 interval = cloud_step_interval(i, samples, length_km, stretch);
		float distance_km = span.x + 0.5 * (interval.x + interval.y);
		vec3 point = cloud_sample_position(origin_km, sun_direction, distance_km, drift);
		float density = erode_cloud_edge(point, drift, cloud_density(point, drift));
		optical_depth += density * EXTINCTION_PER_KM * (interval.y - interval.x);
		if (optical_depth > OPAQUE_OPTICAL_DEPTH) { break; }
	}
	return mix(1.0, exp(-optical_depth), cloud_range_visibility(span.x, range_km));
}

void fragment() {
	vec2 point = ((UV - 0.5) * shadow_domain_m + shadow_center_xz) * KM_PER_METRE;
	vec3 origin = vec3(point.x, shadow_plane_y_m * KM_PER_METRE, point.y);
	float sunlight = 1.0;
	float cell_light = 1.0;
	if (sun_direction.y > 0.0) {
		vec2 drift = cloud_drift_km();
		bool joined_scud;
		vec2 deck = deck_segment(origin, sun_direction, joined_scud);
		vec2 scud = cloud_ray_segment(origin, sun_direction, scud_heights_km(), SCUD_RANGE_KM);
		float low = joined_scud ? 1.0 : cloud_band_transmission(origin, drift, scud, SCUD_RANGE_KM, SCUD_STEP_KM, SCUD_STEP_LIMITS);
		float high = cloud_band_transmission(origin, drift, deck, CLOUD_RANGE_KM, CUMULUS_STEP_KM, CUMULUS_STEP_LIMITS);
		sunlight = low * high;
		if (storm_cell.z > 0.001) {
			vec3 eye = cell_eye(origin), ray = cell_frame(sun_direction);
			cell_light = 1.0 - trace_cell(eye, ray).y;
			cell_light *= 1.0 - core_rain(eye, ray, STORM_RAIN_RANGE_KM).y;
			sunlight *= cell_light;
		}
	}
	COLOR = vec4(sunlight, cell_light, 0.0, 1.0);
}
