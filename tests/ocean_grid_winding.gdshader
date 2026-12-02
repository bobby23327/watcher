shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/ocean_tiles.gdshaderinc"

uniform int tile_side;
uniform sampler2D tile_instances : repeat_disable, filter_nearest;
uniform bool unrestricted;
uniform float orbit_gain = 1.0;

vec2 sample_orbit(vec2 source, float span) {
	vec3 displacement, short_form, projection;
	vec2 slope, raw_orbit;
	mat2 mapping, unrestricted_mapping;
	vec4 hill, curvature;
	sample_mesh_hill_orbits(source, span, ocean_tile_orbit_pitch(span), wave_clock, displacement, slope, mapping,
			short_form, hill, projection, curvature, raw_orbit, unrestricted_mapping);
	return unrestricted ? raw_orbit : displacement.xz;
}

void fragment() {
	ivec2 pixel = ivec2(UV * vec2(textureSize(tile_instances, 0)) * float(tile_side));
	vec4 instance_data = texelFetch(tile_instances, pixel / tile_side, 0);
	if (instance_data.w < 1.0) discard;
	OceanTileVertex tile = ocean_tile_vertex(vec2(pixel % tile_side), instance_data);
	int count = ocean_tile_sample_count(tile);
	vec2 orbit = vec2(0.0);
	for (int i = 0; i < count; i++) {
		vec4 sample_point = ocean_tile_sample_at(tile, i, count);
		vec2 displacement = sample_orbit(sample_point.xy, sample_point.z);
		orbit = i == 0 ? displacement : mix(orbit, displacement, sample_point.w);
	}
	COLOR = vec4(orbit * orbit_gain, 0.0, 1.0);
}
