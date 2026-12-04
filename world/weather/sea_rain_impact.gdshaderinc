#ifndef WATCHER_SEA_RAIN_IMPACT
#define WATCHER_SEA_RAIN_IMPACT

// Localized sea-surface rain impact: flattens specular sharpness and layers a low-contrast
// splash-vapor mist disk right where heavy rain shafts hammer the water.
float sea_rain_roughness(float base_roughness, float rain_mask, float foam) {
	if (rain_mask <= 0.001) { return base_roughness; }
	float target = max(base_roughness, mix(0.28, 0.50, rain_mask));
	return mix(base_roughness, target, rain_mask * 0.68 * (1.0 - foam));
}

vec3 sea_rain_foot_mist_color(vec3 sky_fill, vec3 sun_color, float sun_visibility, vec3 aurora_tint, float wall_sky) {
	const vec3 MIST_ALBEDO = vec3(0.76, 0.81, 0.85);
	vec3 ambient = sky_fill * mix(0.55, 1.0, sun_visibility) + aurora_tint * 0.35;
	vec3 direct = sun_color * (0.16 * sun_visibility);
	return MIST_ALBEDO * (ambient * wall_sky + direct);
}

void apply_sea_rain_foot_mist(float rain_mask, float normal_to_eye, float foam, vec3 mist_color,
		inout vec3 albedo, inout vec3 emission) {
	if (rain_mask <= 0.001) { return; }
	float grazing = pow(1.0 - clamp(normal_to_eye, 0.0, 1.0), 1.6);
	float mist = clamp(rain_mask * mix(0.11, 0.32, grazing) * (1.0 - 0.50 * foam), 0.0, 0.42);
	albedo *= 1.0 - mist * 0.65;
	emission = mix(emission, mist_color, mist);
}

#endif
