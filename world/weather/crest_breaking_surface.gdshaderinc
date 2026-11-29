#include "res://world/weather/ocean_surface.gdshaderinc"

vec2 parcel_crest_slope(vec4 hill, mat2 mapping, vec2 gradient) {
	return ocean_world_gradient(mapping, gradient - hill.yz);
}

float parcel_breaking_weight(vec2 source, vec4 hill, float elevation, mat2 mapping, vec2 gradient, float mean_depth_m) {
	// The slowly moving hill carries the breaker. Its full elevation is water depth, not the height of a breaking crest.
	return hill_breaking_weight(source, hill, elevation - hill.x, 1.0 - determinant(mapping),
			parcel_crest_slope(hill, mapping, gradient), mean_depth_m + hill.x);
}

float sample_breaking_surface(vec2 source, float span, float clock, out vec3 displacement,
		out vec2 gradient, out mat2 mapping, out vec4 hill, out mat2 unrestricted_mapping) {
	vec4 compression;
	vec3 short_form;
	float attenuation = sample_hill_swell_orbits(source, span, clock, displacement, gradient, mapping,
			compression, short_form, hill, unrestricted_mapping);
	apply_local_surface(source, attenuation, clock, mapping, displacement, gradient);
	return attenuation;
}
