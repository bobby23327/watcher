shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/maritime_cloud_density.gdshaderinc"

uniform vec3 sun_direction;
uniform float shadow_domain_m;
const int REFERENCE_STEPS = 240;

void fragment() {
	vec2 surface = (UV - 0.5) * shadow_domain_m * KM_PER_METRE;
	vec3 origin = vec3(surface.x, 0.0, surface.y);
	vec2 cumulus = cumulus_heights_km();
	vec2 span = cloud_ray_segment(origin, sun_direction, vec2(scud_heights_km().x, cumulus.y), CLOUD_RANGE_KM);
	float step_km = (span.y - span.x) / float(REFERENCE_STEPS);
	vec2 drift = cloud_drift_km();
	vec2 optical_depth = vec2(0.0);
	for (int i = 0; i < REFERENCE_STEPS; i++) {
		float along = span.x + (float(i) + 0.5) * step_km;
		vec3 point = cloud_sample_position(origin, sun_direction, along, drift);
		float density = erode_cloud_edge(point, drift, cloud_density(point, drift));
		bool low = point.y < cumulus.x;
		if (!low || along < SCUD_RANGE_KM) {
			optical_depth += (low ? vec2(0.0, density) : vec2(density, 0.0)) * EXTINCTION_PER_KM * step_km;
		}
	}
	COLOR = vec4(exp(-optical_depth), 0.0, 1.0);
}
