uniform sampler2D sea_cloud_earlier : hint_default_white, repeat_disable, filter_linear;
uniform sampler2D sea_cloud_later : hint_default_white, repeat_disable, filter_linear;
uniform float sea_cloud_domain_m = 8192.0;
uniform float sea_cloud_blend = 1.0;
uniform float sea_cloud_active = 0.0;
uniform float island_solar_gain = 1.0;

const float CLOUD_EDGE_START = 0.44;
const float SOLAR_DIRECTION_MATCH = 0.99995;

float solar_cloud_transmission(vec3 surface, vec3 to_sun) {
	if (sea_cloud_active <= 0.0 || to_sun.y <= 0.0) { return 1.0; }
	// The projection starts at sea level. Follow the receiver's ray down to that plane.
	vec2 receiver = surface.xz - surface.y * to_sun.xz / to_sun.y;
	vec2 uv = receiver / sea_cloud_domain_m + 0.5;
	float earlier = textureLod(sea_cloud_earlier, uv, 0.0).r;
	float later = textureLod(sea_cloud_later, uv, 0.0).r;
	vec2 offset = abs(uv - 0.5);
	float margin = 1.0 - smoothstep(CLOUD_EDGE_START, 0.5, max(offset.x, offset.y));
	float transmission = mix(1.0, mix(earlier, later, sea_cloud_blend), margin * sea_cloud_active);
	return transmission / island_solar_gain;
}
