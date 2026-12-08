shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/maritime_cloud_density.gdshaderinc"
#include "res://world/weather/supercell.gdshaderinc"
#include "res://world/weather/cloud_wall_field.gdshaderinc"

uniform vec3 sun_direction = vec3(0.0, 1.0, 0.0);
uniform float shadow_domain_m;
uniform vec2 shadow_center_xz;
uniform float shadow_plane_y_m = 0.0;
uniform float background_rain_intensity = 0.0;
uniform bool bounded_storm_projection = false;
uniform bool rain_projection_enabled = true;
uniform vec4 storm_light_bounds[5];
uniform vec4 storm_rain_bounds[5];
const float OPAQUE_OPTICAL_DEPTH = 7.0;
const float RAIN_BASE_HEIGHT_KM = 1.05;

bool within_projection(vec2 point, vec4 bounds) {
	return all(greaterThanEqual(point, bounds.xy)) && all(lessThanEqual(point, bounds.zw));
}

float projected_cell_transmission(vec3 origin) {
	if (!bounded_storm_projection) return multi_cell_transmission(origin, sun_direction);
	float transmission = 1.0;
	for (int i = 0; i <= storm_neighbor_count; i++) {
		if (transmission < 0.001) break;
		if (within_projection(origin.xz, storm_light_bounds[i])) {
			transmission *= cell_transmission(storm_at(i), origin, sun_direction);
		}
	}
	return transmission;
}

float cell_surface_rain(ConvectiveCell cell, vec2 world_xz_km) {
	float precipitation = cell.location.z * cell.evolution.z;
	if (precipitation <= 0.001) { return 0.0; }
	vec2 rel = world_xz_km - cell.location.xy;
	if (cell.compact) {
		vec2 tilt = rain_slope * 1.2;
		float r = length(rel - tilt);
		return precipitation * 0.72 * (1.0 - smoothstep(0.45, 1.65, r));
	}
	vec3 local = cell_frame(cell, vec3(rel.x, 0.0, rel.y));
	vec2 tilt = core_tilt(cell);
	vec2 shifted = local.xz - tilt * RAIN_CORE_KM.y;
	float lobes = max(rain_lobe(shifted, cell.forward_rain),
			max(rain_lobe(shifted, cell.rear_rain), rain_lobe(shifted, cell.hook_rain)));
	return precipitation * lobes;
}

float wall_surface_rain(vec2 world_xz_km) {
	if (cloud_wall_front.w <= 0.0) { return 0.0; }
	float depth_km = cloud_wall_depth(world_xz_km);
	if (depth_km <= -0.05) { return 0.0; }
	float ramp = smoothstep(-0.05, 0.50, depth_km);
	vec2 normal = cloud_wall_front.xy;
	float along = dot(world_xz_km + cloud_wall_motion.xy, vec2(-normal.y, normal.x));
	float band = 0.65 + 0.35 * sin(along * 1.65 + cloud_wall_motion.w * 6.2831853);
	return cloud_wall_front.w * ramp * band;
}

float sea_surface_rain_intensity(vec2 world_xz_km, vec2 drift) {
	float rain = 0.0;
	if (background_rain_intensity > 0.001 || squall > 0.15) {
		vec2 source_xz = world_xz_km + cloud_chart_origin_km - rain_slope * RAIN_BASE_HEIGHT_KM - drift;
		float bank = maritime_bank(source_xz);
		float cloud_rain = smoothstep(0.42, 0.84, bank);
		rain = max(background_rain_intensity * mix(0.45, 1.0, cloud_rain),
				squall * 0.58 * smoothstep(0.55, 0.90, bank));
	}
	for (int i = 0; i <= storm_neighbor_count; i++) {
		if (!bounded_storm_projection || within_projection(world_xz_km, storm_rain_bounds[i])) {
			rain = max(rain, cell_surface_rain(storm_at(i), world_xz_km));
		}
	}
	rain = max(rain, wall_surface_rain(world_xz_km));
	return clamp(rain * (1.0 - anomaly), 0.0, 1.0);
}

float cloud_band_transmission(vec3 origin_km, vec2 drift, vec2 span, float range_km, float target_step_km, vec2 step_limits) {
	if (span.y <= span.x) { return 1.0; }
	float length_km = span.y - span.x;
	int samples = int(clamp(ceil(length_km / target_step_km), step_limits.x, step_limits.y));
	float stretch = max(0.0, 1.0 - target_step_km * float(samples) / length_km);
	float optical_depth = 0.0;
	for (int i = 0; i < samples; i++) {
		vec2 interval = cloud_step_interval(i, float(samples), length_km, stretch);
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
	vec2 drift = cloud_drift_km();
	float sunlight = 1.0;
	float cell_light = 1.0;
	if (sun_direction.y > 0.0) {
		bool joined_scud;
		vec2 deck = deck_segment(origin, sun_direction, joined_scud);
		vec2 scud = cloud_ray_segment(origin, sun_direction, scud_heights_km(), SCUD_RANGE_KM);
		float low = joined_scud ? 1.0 : cloud_band_transmission(origin, drift, scud, SCUD_RANGE_KM, SCUD_STEP_KM, SCUD_STEP_LIMITS);
		float high = cloud_band_transmission(origin, drift, deck, CLOUD_RANGE_KM, CUMULUS_STEP_KM, CUMULUS_STEP_LIMITS);
		sunlight = low * high;
		cell_light = projected_cell_transmission(origin);
		sunlight *= cell_light;
	}
	float surface_rain = rain_projection_enabled && legacy_precipitation_enabled ? sea_surface_rain_intensity(point, drift) : 0.0;
	COLOR = vec4(sunlight, cell_light, surface_rain, 1.0);
}
