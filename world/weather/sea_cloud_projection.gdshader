shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/maritime_cloud_density.gdshaderinc"

uniform vec3 sun_direction = vec3(0.0, 1.0, 0.0);
uniform float shadow_domain_m;
const int SUN_RAY_SAMPLES = 40;
const float OPAQUE_OPTICAL_DEPTH = 7.0;

float direct_transmission(vec3 origin_km) {
	if (sun_direction.y <= 0.0) { return 1.0; }
	vec2 span = cloud_ray_segment(origin_km, sun_direction, vec2(cloud_base_km(), CLOUD_TOP_KM));
	float length_km = max(0.0, span.y - span.x);
	float step_km = length_km / float(SUN_RAY_SAMPLES);
	vec2 drift = WIND_KM_PER_SECOND * cloud_clock;
	float optical_depth = 0.0;
	for (int i = 0; i < SUN_RAY_SAMPLES; i++) {
		float distance_km = span.x + (float(i) + 0.5) * step_km;
		vec3 point = cloud_sample_position(origin_km, sun_direction, distance_km, drift);
		optical_depth += erode_cloud_edge(point, drift, cloud_density(point)) * EXTINCTION_PER_KM * step_km;
		if (optical_depth > OPAQUE_OPTICAL_DEPTH) { break; }
	}
	return exp(-optical_depth);
}

void fragment() {
	vec2 point = (UV - 0.5) * shadow_domain_m * KM_PER_METRE;
	COLOR = vec4(vec3(direct_transmission(vec3(point.x, 0.0, point.y))), 1.0);
}
