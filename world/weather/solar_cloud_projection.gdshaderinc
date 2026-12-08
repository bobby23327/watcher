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
uniform vec4 sea_cloud_far_centers = vec4(0.0); // xy=earlier far center, zw=later far center (world metres)
uniform bool sea_cloud_has_far_centers = false;
uniform float sea_cloud_domain_m = 16384.0;
uniform float sea_cloud_near_domain_m = 1024.0;
uniform float sea_cloud_blend = 1.0;
uniform float sea_cloud_near_blend = 1.0;
uniform float sea_cloud_active = 0.0;
uniform float sea_cloud_near_active = 0.0;
uniform float sea_rain_map_active = 0.0;
uniform float island_solar_gain = 1.0;

const float CLOUD_EDGE_START = 0.44;
const float CLOUD_NEAR_EDGE_START = 0.39;
const float SOLAR_DIRECTION_MATCH = 0.99995;

float cloud_projection_weight(vec2 uv, float edge_start) {
	vec2 offset = abs(uv - 0.5);
	return 1.0 - smoothstep(edge_start, 0.5, max(offset.x, offset.y));
}

struct CloudProjection {
	vec2 center;
	vec4 light;
	bool slanted;
};

CloudProjection cloud_projection(vec2 center, vec4 light, vec3 to_sun) {
	if (light.y <= 0.0) { light = vec4(to_sun, 0.0); }
	return CloudProjection(center, light, light.y > 0.0001);
}

vec3 cloud_projected_sample_rb(sampler2D atlas, vec3 surface, CloudProjection projection, float domain, float edge) {
	vec2 receiver = surface.xz - projection.center;
	if (projection.slanted) {
		receiver -= (surface.y - projection.light.w) * projection.light.xz / projection.light.y;
	}
	vec2 uv = receiver / domain + 0.5;
	float weight = cloud_projection_weight(uv, edge);
	if (weight <= 0.0) { return vec3(0.0); }
	vec4 tex = textureLod(atlas, uv, 0.0);
	return vec3(tex.r * weight, weight, tex.b * weight);
}

struct CloudCascadeProjection {
	CloudProjection earlier;
	CloudProjection later;
	float blend;
};

vec3 cloud_cascade_sample_rb(sampler2D earlier, sampler2D later, vec3 surface,
		CloudCascadeProjection projection, float domain, float edge) {
	// Each buffer keeps its own ray and texel-snapped center during interpolation.
	if (projection.blend >= 1.0) { return cloud_projected_sample_rb(later, surface, projection.later, domain, edge); }
	vec3 old_sample = cloud_projected_sample_rb(earlier, surface, projection.earlier, domain, edge);
	if (projection.blend <= 0.0) { return old_sample; }
	return mix(old_sample, cloud_projected_sample_rb(later, surface, projection.later, domain, edge), projection.blend);
}

vec2 cloud_far_earlier_center() {
	return sea_cloud_has_far_centers ? sea_cloud_far_centers.xy : sea_cloud_center_xz;
}

vec2 cloud_far_later_center() {
	return sea_cloud_has_far_centers ? sea_cloud_far_centers.zw : sea_cloud_center_xz;
}

CloudCascadeProjection far_cloud_projection(vec3 to_sun) {
	return CloudCascadeProjection(cloud_projection(cloud_far_earlier_center(), sea_cloud_earlier_projection, to_sun),
			cloud_projection(cloud_far_later_center(), sea_cloud_later_projection, to_sun), sea_cloud_blend);
}

CloudCascadeProjection near_cloud_projection(vec3 to_sun) {
	return CloudCascadeProjection(cloud_projection(sea_cloud_center_xz, sea_cloud_near_earlier_projection, to_sun),
			cloud_projection(sea_cloud_center_xz, sea_cloud_near_later_projection, to_sun), sea_cloud_near_blend);
}

vec3 daylight_cached_cloud_and_rain(vec3 surface, CloudCascadeProjection near_projection, CloudCascadeProjection far_projection) {
	vec3 near_cloud = vec3(0.0);
	if (sea_cloud_near_active > 0.0) {
		near_cloud = sea_cloud_near_active * cloud_cascade_sample_rb(sea_cloud_near_earlier, sea_cloud_near_later,
				surface, near_projection, sea_cloud_near_domain_m, CLOUD_NEAR_EDGE_START);
	}
	if (near_cloud.y >= 1.0) {
		return vec3(mix(vec2(1.0, 0.0), near_cloud.xy, sea_cloud_active), near_cloud.z * sea_rain_map_active);
	}
	vec3 far_cloud = cloud_cascade_sample_rb(sea_cloud_earlier, sea_cloud_later, surface,
			far_projection, sea_cloud_domain_m, CLOUD_EDGE_START);
	// Uncovered pixels retain normal direct sunlight when neither projection covers their light ray.
	vec3 combined = near_cloud + (1.0 - near_cloud.y) * far_cloud;
	combined.x += 1.0 - combined.y;
	return vec3(mix(vec2(1.0, 0.0), combined.xy, sea_cloud_active), combined.z * sea_rain_map_active);
}

vec3 cached_cloud_and_rain(vec3 surface, vec3 to_sun) {
	if (sea_cloud_active > 0.0 && to_sun.y > 0.0) {
		return daylight_cached_cloud_and_rain(surface, near_cloud_projection(to_sun), far_cloud_projection(to_sun));
	}
	if (sea_rain_map_active <= 0.0) { return vec3(1.0, 0.0, 0.0); }
	CloudProjection earlier = CloudProjection(cloud_far_earlier_center(), vec4(0.0), false);
	CloudProjection later = CloudProjection(cloud_far_later_center(), vec4(0.0), false);
	CloudCascadeProjection projection = CloudCascadeProjection(earlier, later, sea_cloud_blend);
	vec3 night_far = cloud_cascade_sample_rb(sea_cloud_earlier, sea_cloud_later, surface,
			projection, sea_cloud_domain_m, CLOUD_EDGE_START);
	return vec3(1.0, 0.0, night_far.z);
}

vec2 cached_cloud_transmission_and_coverage(vec3 surface, vec3 to_sun) {
	return cached_cloud_and_rain(surface, to_sun).xy;
}

vec3 solar_cloud_and_rain(vec3 surface, vec3 to_sun) {
	float beam = 1.0;
	if (cloud_wall_front.w > 0.0 && to_sun.y > 0.0) {
		beam = wall_beam_transmission(surface, to_sun);
	}
	vec3 sample_rb = cached_cloud_and_rain(surface, to_sun);
	if (beam <= 0.0) { return vec3(0.0, 1.0, sample_rb.z); }
	return vec3(sample_rb.x * beam, sample_rb.y, sample_rb.z);
}

vec2 solar_cloud_transmission_and_coverage(vec3 surface, vec3 to_sun) {
	return solar_cloud_and_rain(surface, to_sun).xy;
}

float sea_surface_rain_mask(vec3 surface, vec3 to_sun) {
	return cached_cloud_and_rain(surface, to_sun).z;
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
