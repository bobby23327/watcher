#include "res://world/weather/maritime_sky.gdshaderinc"

uniform bool compositor_clouds = false;

#ifdef SKY_NATIVE_FOG_PROBES
uniform bool atmosphere_aerial_compositor = false;
#endif

vec3 maritime_view_background(vec3 eye_km, vec3 ray) {
	float sea_km;
	vec3 radiance;
	if (maritime_sea_hit(eye_km, ray, sea_km)) {
		vec2 point = eye_km.xz + ray.xz * sea_km;
		vec3 water = weather_air_path(maritime_far_sea_radiance(ray, point, squall, anomaly), ray, sea_km);
		radiance = maritime_fog_layer(vec4(water, 1.0), eye_km, ray, sea_km).rgb;
	} else {
		radiance = clear_sky(eye_km, ray, 1.0);
	}
	float veil = maritime_horizon_veil(eye_km, ray.y, squall);
	if (veil <= 0.0) { return radiance; }
	float tangent = maritime_tangent_km(eye_km.y - maritime_sea_level_km);
	float optical = maritime_wall_optical_depth(eye_km, ray, vec2(maritime_native_fog_km, tangent),
			maritime_sea_level_km, cloud_wall_front);
	vec3 tint = maritime_visibility_profile.rgb;
	vec3 horizon = mix(maritime_wall_airlight(tint), tint, exp(-optical));
	return mix(radiance, horizon, veil);
}

void sky() {
	vec3 eye_km = POSITION * KM_PER_METRE;
	// A native screen raymarch would still compile even when the compositor always supplies these clouds.
	#if defined(SKY_COMPOSITED) && CURRENT_RENDERER == RENDERER_FORWARD_PLUS
	const bool use_cloud_compositor = true;
	#else
	bool use_cloud_compositor = compositor_clouds;
	#endif
#ifdef SKY_NATIVE_FOG_PROBES
	if (AT_QUARTER_RES_PASS) {
		COLOR = vec3((use_cloud_compositor || atmosphere_aerial_compositor) && !AT_CUBEMAP_PASS ? 1.0 : 0.0);
	} else
#endif
	if (use_cloud_compositor && !AT_CUBEMAP_PASS) {
		COLOR = AT_HALF_RES_PASS ? vec3(0.0) : maritime_view_background(eye_km, EYEDIR);
		ALPHA = AT_HALF_RES_PASS ? 0.0 : 1.0;
	} else if (AT_HALF_RES_PASS) {
		vec4 clouds = sky_cloud_layers(eye_km, EYEDIR, FRAGCOORD.xy);
		COLOR = clouds.rgb;
		ALPHA = clouds.a;
	} else {
		vec3 background = AT_CUBEMAP_PASS ? clear_sky(eye_km, EYEDIR, 1.0) : maritime_view_background(eye_km, EYEDIR);
		COLOR = HALF_RES_COLOR.rgb + background * (1.0 - HALF_RES_COLOR.a);
	}
}
