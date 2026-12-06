shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/ocean_tiles.gdshaderinc"

uniform int tile_side;
uniform sampler2D tile_instances : repeat_disable, filter_nearest;
uniform int orbit_probe;
uniform float orbit_gain = 1.0;

const int PROBE_LIMITED = 0;
const int PROBE_UNRESTRICTED = 1;
const int PROBE_SWELL = 2;
const int PROBE_WIND = 3;

vec3 sample_orbit(vec2 source, float span) {
	if (orbit_probe != PROBE_LIMITED) {
		HillSurfaceOrbit surface = sample_hill_surface_orbit_input(source, span, wave_clock, 0.0, true);
		vec2 swell = surface.bands.swell.displacement.xz;
		vec2 wind = surface.bands.wind.displacement.xz;
		vec2 detail = surface.bands.detail.displacement.xz;
		if (orbit_probe == PROBE_UNRESTRICTED) return vec3(swell + wind + detail, 0.0);
		vec2 band = orbit_probe == PROBE_SWELL ? swell : (orbit_probe == PROBE_WIND ? wind : detail);
		return vec3(band, surface.open_water.x);
	}
	vec3 displacement, short_form, projection;
	vec2 slope, raw_orbit;
	mat2 mapping, unrestricted_mapping;
	vec4 hill, curvature;
	sample_mesh_hill_orbits(source, span, ocean_tile_orbit_pitch(span), wave_clock, displacement, slope, mapping,
			short_form, hill, projection, curvature, raw_orbit, unrestricted_mapping);
	return vec3(displacement.xz, 0.0);
}

void fragment() {
	ivec2 pixel = ivec2(UV * vec2(textureSize(tile_instances, 0)) * float(tile_side));
	vec4 instance_data = texelFetch(tile_instances, pixel / tile_side, 0);
	if (instance_data.w < 1.0) discard;
	OceanTileVertex tile = ocean_tile_vertex(vec2(pixel % tile_side), instance_data);
	int count = ocean_tile_sample_count(tile);
	vec3 orbit = vec3(0.0);
	for (int i = 0; i < count; i++) {
		vec4 sample_point = ocean_tile_sample_at(tile, i, count);
		vec3 displacement = sample_orbit(sample_point.xy, sample_point.z);
		orbit = i == 0 ? displacement : mix(orbit, displacement, sample_point.w);
	}
	COLOR = vec4(orbit.xy * orbit_gain, orbit.z, 1.0);
}
