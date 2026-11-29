shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://tests/ocean_hill_tangent_fixture.gdshaderinc"
#include "res://world/weather/hills/ocean_hill_mesh_tangents.gdshaderinc"

uniform vec2 patch;
uniform float patch_m = 28.0;
uniform int curvature_mode = 1;
varying vec4 original_basis;
varying vec4 original_slopes;
varying vec4 short_and_area;
varying vec4 projection_data;
varying vec2 physical_xz;
varying vec2 broad_slope;
varying vec4 previous_slopes;
varying vec4 previous_basis;
varying vec4 previous_short;

const vec2 SHORE_SLOPE = vec2(0.026, -0.012);
const float SHORT_RATIO = 0.42;

void vertex() {
	vec2 q = patch + (UV - 0.5) * patch_m;
	vec4 hill = ocean_hill_sample(q);
	broad_slope = hill.yz;
	HillWaveFrame frame = hill_wave_frame(hill, hill_wave_control_mask(q));
	vec2 gradient;
	mat2 mapping;
	vec3 wave = orbit_wave(q, gradient, mapping);
	vec3 short_form = SHORT_RATIO * vec3(gradient, wave.y);
	projection_data = vec4(SHORE_SLOPE, frame.amplitude * hill_optical_controls.x * vec2(wave.y, short_form.z));
	vec3 exact_wave = wave, exact_short = short_form;
	vec2 exact_gradient = gradient;
	mat2 exact_mapping = mapping;
	couple_hill_surface(q, 0.22, hill, frame, exact_wave, exact_gradient, exact_mapping, exact_short);
	mat2 exact_basis = transpose(inverse(exact_mapping));
	previous_slopes = vec4(exact_basis * (exact_gradient - hill.yz) + SHORE_SLOPE, exact_basis * exact_gradient + SHORE_SLOPE);
	previous_basis = vec4(exact_basis[0], exact_basis[1]);
	previous_short = vec4(exact_basis * exact_short.xy, exact_short.z, 1.0 - determinant(exact_mapping));
	couple_hill_tangents(hill, frame, vec3(0.0), vec3(0.0), wave, gradient, mapping, short_form);
	mat2 basis = transpose(inverse(mapping));
	original_slopes = vec4(basis * (gradient - hill.yz) + SHORE_SLOPE, basis * gradient + SHORE_SLOPE);
	original_basis = vec4(basis[0], basis[1]);
	short_and_area = vec4(basis * short_form.xy, short_form.z, 1.0 - determinant(mapping));
	physical_xz = q + wave.xz;
}

void fragment() {
	HillMeshTangents face = HillMeshTangents(original_slopes, original_basis, short_and_area);
	if (curvature_mode != 0) face = hill_mesh_tangents(physical_xz, mat2(1.0), broad_slope, projection_data,
			original_slopes, original_basis, short_and_area.xyz, short_and_area.w);
	if (curvature_mode == 2) face = HillMeshTangents(previous_slopes, previous_basis, previous_short);
	vec2 q = patch + (UV - 0.5) * patch_m;
	vec4 hill = ocean_hill_sample(q);
	const vec2 DELTA_M = vec2(0.025, 0.0);
	vec3 dx = (final_point(q + DELTA_M) - final_point(q - DELTA_M)) / (2.0 * DELTA_M.x);
	vec3 dz = (final_point(q + DELTA_M.yx) - final_point(q - DELTA_M.yx)) / (2.0 * DELTA_M.x);
	mat2 map = mat2(dx.xz, dz.xz);
	mat2 basis = transpose(inverse(map));
	vec2 gradient = vec2(dx.y, dz.y);
	vec2 reference_fft = basis * (gradient - hill.yz);
	float total_error = length(face.slopes.zw - (basis * gradient + SHORE_SLOPE));
	float sea_error = length(face.slopes.xy - (reference_fft + SHORE_SLOPE));
	float ink_error = length(face.short_and_compression.xy - SHORT_RATIO * reference_fft);
	float map_error = max(length(face.inverse_map.xy - basis[0]), length(face.inverse_map.zw - basis[1]));
	float area_error = abs(face.short_and_compression.w - (1.0 - determinant(map)));
	if (curvature_mode == 3) {
		total_error = length(face.slopes.zw - previous_slopes.zw);
		sea_error = length(face.slopes.xy - previous_slopes.xy);
		ink_error = length(face.short_and_compression.xy - previous_short.xy);
		map_error = max(length(face.inverse_map.xy - previous_basis.xy), length(face.inverse_map.zw - previous_basis.zw));
		area_error = abs(face.short_and_compression.w - previous_short.w);
	}
	COLOR = vec4(max(total_error, max(sea_error, ink_error)), map_error, 0.03125 + area_error, 1.0);
}
