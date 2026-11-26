uniform sampler2D sea_cloud_earlier : hint_default_white, repeat_disable, filter_linear;
uniform sampler2D sea_cloud_later : hint_default_white, repeat_disable, filter_linear;
uniform sampler2D sea_cloud_near_earlier : hint_default_white, repeat_disable, filter_linear;
uniform sampler2D sea_cloud_near_later : hint_default_white, repeat_disable, filter_linear;
uniform vec2 sea_cloud_center_xz = vec2(0.0);
uniform float sea_cloud_domain_m = 8192.0;
uniform float sea_cloud_near_domain_m = 1024.0;
uniform float sea_cloud_blend = 1.0;
uniform float sea_cloud_near_blend = 1.0;
uniform float sea_cloud_active = 0.0;
uniform float sea_cloud_near_active = 0.0;
uniform float island_solar_gain = 1.0;

const float CLOUD_EDGE_START = 0.44;
const float CLOUD_NEAR_EDGE_START = 0.39;
const float SOLAR_DIRECTION_MATCH = 0.99995;

float cloud_projection_weight(vec2 uv, float edge_start) {
	vec2 offset = abs(uv - 0.5);
	return 1.0 - smoothstep(edge_start, 0.5, max(offset.x, offset.y));
}

float cloud_map_transmission(sampler2D earlier, sampler2D later, vec2 uv, float blend) {
	if (blend == 1.0) { return textureLod(later, uv, 0.0).r; }
	if (blend == 0.0) { return textureLod(earlier, uv, 0.0).r; }
	return mix(textureLod(earlier, uv, 0.0).r, textureLod(later, uv, 0.0).r, blend);
}

float projected_cloud_transmission(vec2 receiver, vec2 far_uv, float far_weight) {
	vec2 near_uv = receiver / sea_cloud_near_domain_m + 0.5;
	float near_weight = cloud_projection_weight(near_uv, CLOUD_NEAR_EDGE_START) * sea_cloud_near_active;
	float near_light = 1.0;
	if (near_weight > 0.0) {
		near_light = cloud_map_transmission(sea_cloud_near_earlier, sea_cloud_near_later, near_uv, sea_cloud_near_blend);
	}
	if (near_weight >= 1.0) { return mix(1.0, near_light, sea_cloud_active); }
	float far_light = 1.0;
	if (far_weight > 0.0) {
		far_light = cloud_map_transmission(sea_cloud_earlier, sea_cloud_later, far_uv, sea_cloud_blend);
	}
	return mix(1.0, mix(mix(1.0, far_light, far_weight), near_light, near_weight), sea_cloud_active);
}

float solar_cloud_direct_transmission(vec3 surface, vec3 to_sun) {
	if (sea_cloud_active <= 0.0 || to_sun.y <= 0.0) { return 1.0; }
	// The maps store rays from sea level. Project the receiver down along the light ray.
	vec2 receiver = surface.xz - surface.y * to_sun.xz / to_sun.y - sea_cloud_center_xz;
	vec2 far_uv = receiver / sea_cloud_domain_m + 0.5;
	return projected_cloud_transmission(receiver, far_uv, cloud_projection_weight(far_uv, CLOUD_EDGE_START));
}

float solar_cloud_reference_gain(vec3 to_sun) {
	return sea_cloud_active > 0.0 && to_sun.y > 0.0 ? island_solar_gain : 1.0;
}

float solar_cloud_transmission(vec3 surface, vec3 to_sun) {
	return solar_cloud_direct_transmission(surface, to_sun) / solar_cloud_reference_gain(to_sun);
}
