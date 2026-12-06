float hill_direct_light() {
	// sea_sun_visibility compensates for the island-wide light carrier. Pigment needs the absolute local sun fraction.
	float carrier = solar_cloud_reference_gain(sea_scatter_to_sun) * cloud_wall_light_carriers.x;
	return clamp(sea_sun_visibility * carrier, 0.0, 1.0);
}

vec3 hill_water_tint() {
	if (!hill_surface_active) return vec3(1.0);
	float valley = smoothstep(0.0, 12.0, -hill_face.x);
	float crest = smoothstep(1.0, 16.0, hill_face.x);
	// Keep directional hill-slope relief legible under overcast storm decks while strengthening it in direct sun.
	float face = -dot(hill_face.yz, normalize(sea_scatter_to_sun).xz);
	float bands = smoothstep(-0.26, -0.08, face) + smoothstep(-0.07, 0.07, face) + smoothstep(0.08, 0.26, face) - 1.5;
	float light_relief = mix(0.32, 1.0, hill_direct_light());
	float shade = 1.0 + light_relief * (0.32 * face + 0.15 * hill_optical_controls.w * bands);
	vec3 body = mix(vec3(1.0), vec3(0.30, 0.43, 0.78), valley);
	body = mix(body, vec3(1.08, 1.13, 1.12), 0.55 * crest);
	return shade * body;
}

vec3 hill_transmission_tint(vec3 eye_ray) {
	if (!hill_surface_active) return vec3(1.0);
	float crest = sea_thin_crest(crest_height, crest_compression) * hill_face.w;
	float toward_sun = smoothstep(0.18, 0.88, dot(eye_ray, normalize(sea_scatter_to_sun)));
	float through = hill_optical_controls.z * crest * toward_sun * hill_direct_light();
	return vec3(1.0) + vec3(0.08, 0.68, 0.82) * through;
}

vec3 hill_elevation_color(float height_m) {
	vec3 datum = vec3(0.13, 0.34, 0.39);
	if (height_m < 0.0) return mix(datum, vec3(0.021, 0.073, 0.26), smoothstep(0.0, 8.0, -height_m));
	return mix(datum, vec3(0.94, 0.66, 0.21), smoothstep(0.0, 14.0, height_m));
}

vec3 hill_analysis_color() {
	if (hill_view_mode == 4) {
		float angle = degrees(atan(length(hill_face.yz)));
		vec3 safe = mix(vec3(0.055, 0.18, 0.27), vec3(0.18, 0.60, 0.43), smoothstep(0.0, 12.0, angle));
		vec3 steep = mix(vec3(0.96, 0.66, 0.17), vec3(0.88, 0.12, 0.12), smoothstep(18.0, 24.0, angle));
		return mix(safe, steep, smoothstep(12.0, 18.0, angle));
	}
	vec3 elevation = hill_elevation_color(hill_face.x);
	if (hill_view_mode == 3) return elevation;
	float level = hill_face.x / hill_contour_interval;
	float width = max(fwidth(level), 0.0001);
	float distance_to_line = abs(fract(level + 0.5) - 0.5);
	float line = (1.0 - smoothstep(0.35, 1.35, distance_to_line / width)) * (1.0 - smoothstep(0.25, 0.9, width));
	return mix(0.58 * elevation, vec3(0.80, 0.91, 0.83), line * smoothstep(0.0001, 0.002, width));
}
