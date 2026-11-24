shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/ocean_surface.gdshaderinc"

uniform float domain_meters;

const int PROBE_WATERLINE = 0;
uniform int probe_mode;
uniform vec2 seam_axis;
uniform vec2 seam_pitch_origin;
const float SEAM_SIDE_METERS = 0.001;

vec2 crest_signals(vec2 source) {
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	sample_swell_surface(source, swell_grid_span_at(source), displacement, gradient, mapping);
	float compression = 1.0 - determinant(mapping);
	float depth_m = coastal_bed_depth_m(source + displacement.xz);
	float breaker = swell_breaking_weight(displacement.y, compression, ocean_world_gradient(mapping, gradient), depth_m);
	return vec2(compression, breaker);
}

vec4 boundary_probe(vec2 source) {
	float pitch = seam_pitch_origin.x;
	float origin = seam_pitch_origin.y;
	vec2 aligned = round((source - origin) / pitch) * pitch + origin;
	vec2 seam = mix(source, aligned, seam_axis);
	vec2 earlier = crest_signals(seam - seam_axis * SEAM_SIDE_METERS);
	vec2 later = crest_signals(seam + seam_axis * SEAM_SIDE_METERS);
	return vec4(abs(later - earlier), max(earlier.y, later.y), 1.0);
}

void fragment() {
	vec2 source = (UV - 0.5) * domain_meters;
	float span = swell_grid_span_at(source);
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	sample_swell_surface(source, span, displacement, gradient, mapping);
	displacement.y += offshore_surface(source + displacement.xz).x;
	COLOR = probe_mode == PROBE_WATERLINE ? vec4(displacement, 1.0) : boundary_probe(source);
}
