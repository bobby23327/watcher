// xyz are the solar, lunar and diffuse gains already present in the scene-wide lighting.
uniform vec3 cloud_wall_light_carriers = vec3(1.0);
uniform vec3 cloud_wall_moon_direction = vec3(0.0, -1.0, 0.0);

float surface_directional_transmission(vec3 surface_m, vec3 to_sun) {
	bool wall_active = cloud_wall_front.w > 0.0;
	if (wall_active && to_sun.y <= 0.0) {
		return wall_beam_transmission(surface_m, cloud_wall_moon_direction) / cloud_wall_light_carriers.y;
	}
	return solar_cloud_transmission(surface_m, to_sun) / (wall_active ? cloud_wall_light_carriers.x : 1.0);
}

vec2 surface_directional_transmission_and_rain(vec3 surface_m, vec3 to_sun) {
	bool wall_active = cloud_wall_front.w > 0.0;
	vec3 sample_rb = solar_cloud_and_rain(surface_m, to_sun);
	if (wall_active && to_sun.y <= 0.0) {
		return vec2(wall_beam_transmission(surface_m, cloud_wall_moon_direction) / cloud_wall_light_carriers.y, sample_rb.z);
	}
	float transmission = sample_rb.x / (solar_cloud_reference_gain(to_sun) * (wall_active ? cloud_wall_light_carriers.x : 1.0));
	return vec2(transmission, sample_rb.z);
}

float wall_horizon_transmission(vec3 surface_m, vec3 direction, float local_skylight) {
	if (cloud_wall_front.w <= 0.0) { return local_skylight; }
	// A sunlit wave still reflects the dark rain curtain when viewed at grazing incidence.
	// Headings looking along the shelf or back into clear air retain their own horizon.
	const float FOREGROUND_AIR_TRANSMISSION = 0.025;
	vec2 position_km = surface_m.xz * 0.001;
	float distant = cloud_wall_cover(position_km + WALL_CURTAIN_REACH_KM * direction.xz);
	if (distant <= 0.0) { return local_skylight; }
	float approach = max(0.002, -dot(direction.xz, cloud_wall_front.xy));
	float range_km = max(0.0, dot(position_km, cloud_wall_front.xy) - cloud_wall_front.z) / approach;
	float blocked = distant * (1.0 - smoothstep(4.0, WALL_CURTAIN_REACH_KM, range_km));
	return min(local_skylight, mix(1.0, FOREGROUND_AIR_TRANSMISSION, blocked));
}

float wall_shelf_reach(float height_m, float elevation) {
	return min(12000.0, max(WALL_SHELF_BASE_KM * 1000.0 - height_m, 4.0) / max(0.012, elevation));
}

vec3 wall_reflection_ray(vec3 ray, vec3 surface_m, vec3 eye_m, out float open_sector) {
	open_sector = 0.0;
	if (cloud_wall_front.w <= 0.0 || ray.y <= 0.0) { return ray; }
	vec3 target = surface_m + ray * wall_shelf_reach(surface_m.y, ray.y);
	float cover = cloud_wall_cover(target.xz * 0.001);
	// An atlas captured beneath the lid can show opaque cloud where the wave's own ray reaches open sky.
	float observer_cover = cover < 1.0 ? cloud_wall_cover(eye_m.xz * 0.001) : 0.0;
	if (observer_cover > 0.0) {
		vec2 eye_target = eye_m.xz + ray.xz * wall_shelf_reach(eye_m.y, ray.y);
		float captured_cover = cloud_wall_cover(eye_target * 0.001);
		float surface_open = 1.0 - cloud_wall_cover(surface_m.xz * 0.001);
		open_sector = max(0.0, captured_cover - cover) * surface_open * observer_cover;
	}
	if (cover <= 0.0) { return ray; }
	vec3 offset = target - eye_m;
	vec3 projected = mix(ray, offset * inversesqrt(max(dot(offset, offset), 1.0)), cover);
	return dot(projected, projected) > 0.0001 ? normalize(projected) : ray;
}

bool surface_celestial_light(vec3 view_light, mat3 view, vec3 to_sun) {
	vec3 direction = cloud_wall_front.w > 0.0 && to_sun.y <= 0.0 ? cloud_wall_moon_direction : to_sun;
	return dot(normalize(view_light), view * direction) > SOLAR_DIRECTION_MATCH;
}
