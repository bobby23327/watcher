const float WATER_TO_AIR_IOR = 1.333;

vec3 reflected_water_column(vec3 ray, vec3 normal, vec2 sounding, float storm, vec3 sky_fill, float sunlight) {
	vec3 reflected = reflect(ray, normal);
	float path_m = max(0.0, sounding.x) / max(0.06, -reflected.y);
	SeaMedium medium = sea_water_medium(storm, 0.0);
	vec3 transmission = exp(-(medium.absorption + medium.scattering) * path_m);
	vec3 seabed = mix(vec3(0.10, 0.086, 0.058), vec3(0.031, 0.049, 0.048), sounding.y) * sky_fill;
	vec3 scatter = sea_volume_source(medium, -reflected, sky_fill, sunlight);
	return mix(scatter, seabed, transmission);
}

vec3 submerged_interface_radiance(vec3 point_km, vec3 normal, vec3 ray, vec2 sounding, vec2 weather, vec3 sky_fill,
		float sunlight, float sky_gain) {
	vec3 reflected = reflected_water_column(ray, normal, sounding, weather.x, sky_fill, sunlight);
	float water_cosine = clamp(dot(normal, ray), 0.0, 1.0);
	float eta = WATER_TO_AIR_IOR;
	float air_cosine_squared = 1.0 - eta * eta * (1.0 - water_cosine * water_cosine);
	if (air_cosine_squared <= 0.0) return reflected;
	float air_cosine = sqrt(air_cosine_squared);
	vec3 air_ray = eta * (ray - water_cosine * normal) + air_cosine * normal;
	// Unpolarized Fresnel transmission tends to zero at the critical angle.
	float s = (eta * water_cosine - air_cosine) / (eta * water_cosine + air_cosine);
	float p = (water_cosine - eta * air_cosine) / (water_cosine + eta * air_cosine);
	float transmission = 1.0 - 0.5 * (s * s + p * p);
	vec3 sky = sea_sky_radiance(point_km, air_ray, 0.0, weather, sky_gain);
	return mix(reflected, sky * (eta * eta), transmission);
}
