#include "res://world/weather/maritime_sky.gdshaderinc"
#include "res://world/weather/solar_cloud_projection.gdshaderinc"
#include "res://world/weather/sea_rain_impact.gdshaderinc"

uniform bool compositor_clouds = false;

#ifdef SKY_NATIVE_FOG_PROBES
uniform bool atmosphere_aerial_compositor = false;
#endif

vec3 maritime_far_sea_sun_glint(vec3 ray, float distance_km, float visibility, float rain_mask) {
	const vec2 sun_fade_in = vec2(0.0, 0.045);
	const vec2 sun_fade_out = vec2(0.20, 0.52);
	const vec2 glint_fade_in_km = vec2(0.7, 1.6);
	float solar_altitude = solar_direction.y;
	if (solar_altitude <= sun_fade_in.x || solar_altitude >= sun_fade_out.y || distance_km <= glint_fade_in_km.x) {
		return vec3(0.0);
	}
	float alignment = dot(vec3(ray.x, -ray.y, ray.z), solar_direction);
	float lobe = smoothstep(mix(0.972, 0.933, max(squall, rain_mask * 0.75)), 0.9995, alignment);
	if (lobe <= 0.0) { return vec3(0.0); }
	float daylight = smoothstep(sun_fade_in.x, sun_fade_in.y, solar_altitude)
			* (1.0 - smoothstep(sun_fade_out.x, sun_fade_out.y, solar_altitude));
	float distance_weight = smoothstep(glint_fade_in_km.x, glint_fade_in_km.y, distance_km);
	float intensity = mix(0.40, 0.14, max(squall, rain_mask * 0.65)) * (1.0 - anomaly) * distance_weight;
	return solar_tint() * (intensity * lobe * daylight * visibility);
}

vec3 maritime_view_background(vec3 eye_km, vec3 ray) {
	float sea_km;
	vec3 radiance;
	if (maritime_sea_hit(eye_km, ray, sea_km)) {
		vec3 point = eye_km + ray * sea_km;
		vec3 cloud_rain = solar_cloud_and_rain(point / KM_PER_METRE, solar_direction);
		float wall_sky = wall_sky_transmission(point.xz);
		vec3 aurora_sea = aurora_far_sea_reflection(ray, squall, anomaly) * wall_sky;
		vec3 sea = maritime_far_sea_radiance(ray, point.xz, squall, anomaly)
				+ maritime_far_sea_sun_glint(ray, sea_km, cloud_rain.x, cloud_rain.z) + aurora_sea;
		if (cloud_rain.z > 0.001) {
			vec3 mist_color = sea_rain_foot_mist_color(horizon_light(ray, squall, anomaly),
					solar_tint() * sky_daylight(), cloud_rain.x, aurora_ambient, wall_sky);
			vec3 dummy_albedo = vec3(0.0);
			apply_sea_rain_foot_mist(cloud_rain.z, -ray.y, 0.0, mist_color, dummy_albedo, sea);
		}
		vec3 water = weather_air_path(sea, ray, sea_km);
		radiance = maritime_fog_layer(vec4(water, 1.0), eye_km, ray, sea_km).rgb;
	} else {
		radiance = clear_sky(eye_km, ray, 1.0);
	}
	float veil = maritime_horizon_veil(eye_km, ray.y, squall);
	if (veil <= 0.0) { return radiance; }
	float tangent = maritime_tangent_km(eye_km.y - maritime_sea_level_km);
	float optical = maritime_wall_optical_depth(eye_km, ray, vec2(maritime_native_fog_km, tangent),
			maritime_sea_level_km, cloud_wall_front);
	vec3 tint = maritime_visibility_airlight(maritime_visibility_profile, ray, solar_direction, physical_atmosphere());
	vec3 horizon = mix(maritime_wall_airlight(maritime_visibility_profile.rgb), tint, exp(-optical));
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
		vec3 background = AT_CUBEMAP_PASS
				? clear_sky(eye_km, EYEDIR, 1.0) + aurora_backdrop(eye_km, EYEDIR)
				: maritime_view_background(eye_km, EYEDIR) + aurora_backdrop(eye_km, EYEDIR);
		COLOR = HALF_RES_COLOR.rgb + background * (1.0 - HALF_RES_COLOR.a);
	}
}
