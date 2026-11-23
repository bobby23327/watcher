#include "res://world/weather/submersion/coastal_shore.gdshaderinc"

const float FOAM_DOMAIN_METERS = 192.0;
const vec2 SHOAL_RADII_METERS = vec2(32.5, 22.5);

vec2 foam_field_uv(vec2 world_xz) {
	return world_xz / FOAM_DOMAIN_METERS + 0.5;
}

float basalt_shoal_distance(vec2 p) {
	float angle = atan(p.y, p.x);
	float coast = 1.0 + 0.035 * sin(5.0 * angle + 1.0) + 0.052 * sin(3.0 * angle);
	float inlet_z = (p.y - 2.0) / 4.2;
	float cleft = (1.0 - smoothstep(-28.0, -17.0, p.x)) * exp(-inlet_z * inlet_z);
	float main_shore = (length(p / SHOAL_RADII_METERS) - coast) * 26.0 + 5.5 * cleft;
	return expanded_coast_distance(p, main_shore);
}
