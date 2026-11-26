uniform vec3 sky_diffuse_l0 = vec3(0.0);
uniform vec3 sky_diffuse_l1_east = vec3(0.0);
uniform vec3 sky_diffuse_l1_up = vec3(0.0);
uniform vec3 sky_diffuse_l1_south = vec3(0.0);
uniform float sky_diffuse_strength : hint_range(0.0, 1.0) = 0.0;

vec3 sky_diffuse_irradiance(vec3 world_normal) {
	vec3 irradiance = sky_diffuse_l0 + world_normal.x * sky_diffuse_l1_east
			+ world_normal.y * sky_diffuse_l1_up + world_normal.z * sky_diffuse_l1_south;
	return max(irradiance, vec3(0.0)) / PI;
}
