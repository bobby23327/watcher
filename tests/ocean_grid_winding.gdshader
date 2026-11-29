shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/ocean_surface.gdshaderinc"

uniform float vertex_side;
uniform bool unrestricted;

void fragment() {
	vec2 uv = floor(UV * vertex_side) / swell_grid_half_intervals - vec2(1.0);
	vec2 source = swell_grid_point(uv) + voyage_grid_center;
	float span = swell_grid_span(max(abs(uv.x), abs(uv.y)));
	vec3 displacement, short_form, projection;
	vec2 slope, raw_orbit;
	mat2 mapping, unrestricted_mapping;
	vec4 hill, curvature;
	sample_mesh_hill_orbits(source, span, wave_clock, displacement, slope, mapping,
			short_form, hill, projection, curvature, raw_orbit, unrestricted_mapping);
	COLOR = vec4(unrestricted ? raw_orbit : displacement.xz, 0.0, 1.0);
}
