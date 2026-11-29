shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://tests/ocean_hill_tangent_fixture.gdshaderinc"

void fragment() {
	vec2 q = (UV - 0.5) * 96.0;
	mat2 mapping;
	vec2 gradient;
	vec3 wave = orbit_wave(q, gradient, mapping);
	vec3 short_form = vec3(gradient, wave.y);
	vec4 hill = ocean_hill_sample(q);
	couple_hill_surface(q, 0.22, hill, hill_wave_frame(hill, hill_wave_control_mask(q)), wave, gradient, mapping, short_form);
	const float STEP = 0.025;
	vec2 e = vec2(STEP, 0.0);
	vec3 dx = (final_point(q + e) - final_point(q - e)) / (2.0 * STEP);
	vec3 dz = (final_point(q + e.yx) - final_point(q - e.yx)) / (2.0 * STEP);
	vec3 east = vec3(mapping[0].x, gradient.x, mapping[0].y);
	vec3 south = vec3(mapping[1].x, gradient.y, mapping[1].y);
	const float OUTPUT_MARKER = 0.03125;
	float determinant_error = abs(determinant(mapping) - determinant(mat2(dx.xz, dz.xz)));
	COLOR = vec4(length(east - dx), length(south - dz), OUTPUT_MARKER + determinant_error, 1.0);
}
