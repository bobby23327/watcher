#ifndef WATCHER_MARITIME_VISIBILITY
#define WATCHER_MARITIME_VISIBILITY

#include "res://world/weather/atmosphere/maritime_visibility_math.gdshaderinc"

uniform vec4 maritime_visibility_profile = vec4(0.0);
uniform float maritime_native_fog_km = 0.0;

vec4 maritime_view_air(vec3 eye_km, vec3 ray, float depth_km, float native_end_km) {
	return maritime_visibility_segment(eye_km, ray, vec2(native_end_km, depth_km),
			maritime_visibility_profile, maritime_sea_level_km, cloud_wall_front, physical_atmosphere());
}

vec4 maritime_fog_layer(vec4 layer, vec3 eye_km, vec3 ray, float depth_km) {
	if (layer.a <= 0.0 || maritime_visibility_profile.w <= 0.0) { return layer; }
	vec4 air = maritime_view_air(eye_km, ray, depth_km, maritime_native_fog_km);
	return vec4(layer.rgb * air.a + air.rgb * layer.a, layer.a);
}

float maritime_horizon_veil(vec3 eye_km, float ray_y) {
	float altitude_km = eye_km.y - maritime_sea_level_km;
	if (altitude_km < MARITIME_MIN_AIR_EYE_KM || maritime_visibility_profile.w <= 0.0) { return 0.0; }
	float tangent_y = -maritime_tangent_km(altitude_km) / (MARITIME_SEA_RADIUS_KM + altitude_km);
	const float horizon_inner_sine = 0.0006;
	const float fair_horizon_outer_sine = 0.016;
	const float squall_horizon_outer_sine = 0.028;
	float wet = smoothstep(MARITIME_LOG_TEN / MARITIME_FAIR_VISIBILITY_KM,
			MARITIME_LOG_TEN / MARITIME_SQUALL_VISIBILITY_KM, maritime_visibility_profile.w);
	float outer = mix(fair_horizon_outer_sine, squall_horizon_outer_sine, wet);
	return 1.0 - smoothstep(horizon_inner_sine, outer, abs(ray_y - tangent_y));
}

#endif
