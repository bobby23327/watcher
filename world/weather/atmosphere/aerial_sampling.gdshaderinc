vec2 atmosphere_angles(vec3 ray) {
	float horizontal_cosine = dot(ray.xz, solar_direction.xz) / max(length(ray.xz) * length(solar_direction.xz), 0.00001);
	return vec2(acos(clamp(horizontal_cosine, -1.0, 1.0)) / ATM_PI, atmosphere_cosine_to_unit(ray.y));
}

vec4 aerial_slice(vec2 angles, float slice) {
	vec2 size = vec2(ATM_AERIAL_ANGLE_SIZE);
	vec2 local_pixel = angles * (size - 1.0) + 0.5;
	local_pixel.y += size.y * slice;
	return textureLod(atmosphere_aerial, local_pixel / (size * vec2(1.0, float(ATM_AERIAL_SLICES))), 0.0);
}

vec4 sample_aerial(vec2 angles, float distance_km) {
	float position = float(ATM_AERIAL_SLICES - 1) * sqrt(clamp(distance_km / ATM_AERIAL_REACH_KM, 0.0, 1.0));
	float earlier = floor(position);
	float later = min(earlier + 1.0, float(ATM_AERIAL_SLICES - 1));
	return mix(aerial_slice(angles, earlier), aerial_slice(angles, later), fract(position));
}

vec4 aerial_perspective(vec3 ray, float distance_km) {
	return sample_aerial(atmosphere_angles(ray), distance_km);
}
