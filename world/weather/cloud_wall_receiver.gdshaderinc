// xyz are the solar, lunar and diffuse gains already present in the scene-wide lighting.
uniform vec3 cloud_wall_light_carriers = vec3(1.0);
uniform vec3 cloud_wall_moon_direction = vec3(0.0, -1.0, 0.0);

float surface_directional_transmission(vec3 surface_m, vec3 to_sun) {
	if (cloud_wall_front.w <= 0.0) { return solar_cloud_transmission(surface_m, to_sun); }
	if (to_sun.y <= 0.0) {
		return wall_beam_transmission(surface_m, cloud_wall_moon_direction) / cloud_wall_light_carriers.y;
	}
	return solar_cloud_transmission(surface_m, to_sun) / cloud_wall_light_carriers.x;
}

vec3 wall_reflection_ray(vec3 ray, vec3 surface_m, vec3 eye_m) {
	if (cloud_wall_front.w <= 0.0 || ray.y <= 0.0) { return ray; }
	// The direction atlas is captured at the eye. Reproject the low shelf onto distant wave faces.
	float reach_m = min(12000.0, max(WALL_SHELF_BASE_KM * 1000.0 - surface_m.y, 4.0) / max(0.012, ray.y));
	vec3 target = surface_m + ray * reach_m;
	float cover = cloud_wall_cover(target.xz * 0.001);
	if (cover <= 0.0) { return ray; }
	vec3 offset = target - eye_m;
	vec3 projected = mix(ray, offset * inversesqrt(max(dot(offset, offset), 1.0)), cover);
	return dot(projected, projected) > 0.0001 ? normalize(projected) : ray;
}

bool surface_celestial_light(vec3 view_light, mat3 view, vec3 to_sun) {
	vec3 direction = cloud_wall_front.w > 0.0 && to_sun.y <= 0.0 ? cloud_wall_moon_direction : to_sun;
	return dot(normalize(view_light), view * direction) > SOLAR_DIRECTION_MATCH;
}
