#include "res://world/weather/cloud_wall_lighting.gdshaderinc"

uniform sampler2D sea_cloud_earlier : hint_default_white, repeat_disable, filter_linear;
uniform sampler2D sea_cloud_later : hint_default_white, repeat_disable, filter_linear;
uniform sampler2D sea_cloud_near_earlier : hint_default_white, repeat_disable, filter_linear;
uniform sampler2D sea_cloud_near_later : hint_default_white, repeat_disable, filter_linear;
uniform vec4 sea_cloud_earlier_projection = vec4(0.0);
uniform vec4 sea_cloud_later_projection = vec4(0.0);
uniform vec4 sea_cloud_near_earlier_projection = vec4(0.0);
uniform vec4 sea_cloud_near_later_projection = vec4(0.0);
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

vec2 cloud_projected_sample(sampler2D atlas, vec3 surface, vec4 projection, float domain, float edge) {
	vec2 receiver = surface.xz - sea_cloud_center_xz - (surface.y - projection.w) * projection.xz / projection.y;
	vec2 uv = receiver / domain + 0.5;
	float weight = cloud_projection_weight(uv, edge);
	return weight > 0.0 ? vec2(textureLod(atlas, uv, 0.0).r * weight, weight) : vec2(0.0);
}

vec2 cloud_cascade_sample(sampler2D earlier, sampler2D later, vec3 surface, vec3 to_sun, vec4 old_projection,
		vec4 new_projection, float domain, float edge, float blend) {
	// Each buffer keeps its own ray during interpolation, including separate reference heights.
	if (old_projection.y <= 0.0) { old_projection = vec4(to_sun, 0.0); }
	if (new_projection.y <= 0.0) { new_projection = vec4(to_sun, 0.0); }
	if (blend >= 1.0) { return cloud_projected_sample(later, surface, new_projection, domain, edge); }
	vec2 old_sample = cloud_projected_sample(earlier, surface, old_projection, domain, edge);
	if (blend <= 0.0) { return old_sample; }
	return mix(old_sample, cloud_projected_sample(later, surface, new_projection, domain, edge), blend);
}

vec2 cached_cloud_transmission_and_coverage(vec3 surface, vec3 to_sun) {
	if (sea_cloud_active <= 0.0 || to_sun.y <= 0.0) { return vec2(1.0, 0.0); }
	vec2 near_cloud = vec2(0.0);
	if (sea_cloud_near_active > 0.0) {
		near_cloud = sea_cloud_near_active * cloud_cascade_sample(sea_cloud_near_earlier, sea_cloud_near_later,
				surface, to_sun, sea_cloud_near_earlier_projection, sea_cloud_near_later_projection,
				sea_cloud_near_domain_m, CLOUD_NEAR_EDGE_START, sea_cloud_near_blend);
	}
	if (near_cloud.y >= 1.0) { return mix(vec2(1.0, 0.0), near_cloud, sea_cloud_active); }
	vec2 far_cloud = cloud_cascade_sample(sea_cloud_earlier, sea_cloud_later, surface, to_sun, sea_cloud_earlier_projection,
			sea_cloud_later_projection, sea_cloud_domain_m, CLOUD_EDGE_START, sea_cloud_blend);
	// Uncovered pixels retain normal direct sunlight when neither projection covers their light ray.
	vec2 combined = near_cloud + (1.0 - near_cloud.y) * far_cloud;
	combined.x += 1.0 - combined.y;
	return mix(vec2(1.0, 0.0), combined, sea_cloud_active);
}

vec2 solar_cloud_transmission_and_coverage(vec3 surface, vec3 to_sun) {
	if (cloud_wall_front.w <= 0.0 || to_sun.y <= 0.0) {
		return cached_cloud_transmission_and_coverage(surface, to_sun);
	}
	float beam = wall_beam_transmission(surface, to_sun);
	if (beam <= 0.0) { return vec2(0.0, 1.0); }
	vec2 light = cached_cloud_transmission_and_coverage(surface, to_sun);
	return vec2(light.x * beam, light.y);
}

float solar_cloud_direct_transmission(vec3 surface, vec3 to_sun) {
	return solar_cloud_transmission_and_coverage(surface, to_sun).x;
}

float solar_cloud_reference_gain(vec3 to_sun) {
	return sea_cloud_active > 0.0 && to_sun.y > 0.0 ? island_solar_gain : 1.0;
}

float solar_cloud_transmission(vec3 surface, vec3 to_sun) {
	return solar_cloud_direct_transmission(surface, to_sun) / solar_cloud_reference_gain(to_sun);
}
