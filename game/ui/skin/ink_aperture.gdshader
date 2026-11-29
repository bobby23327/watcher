shader_type canvas_item;
render_mode unshaded, blend_mix;

uniform vec2 aperture_center = vec2(0.5, 0.5);
uniform vec2 aperture_radii = vec2(0.48, 0.47);
uniform float aperture_feather : hint_range(0.01, 0.4) = 0.11;
uniform float opacity : hint_range(0.0, 1.0) = 1.0;
uniform vec2 phase = vec2(0.0);

void fragment() {
	vec2 aperture = (UV - aperture_center) / aperture_radii;
	float angle = atan(aperture.y, aperture.x + 0.00001);
	float burr = 0.031 * sin(3.0 * angle + phase.x) + 0.022 * sin(7.0 * angle - phase.y);
	burr += 0.011 * sin(17.0 * angle + 0.6 * sin(9.0 * angle));
	float distance_to_edge = length(aperture) + burr;
	vec2 panel_edge = min(UV, 1.0 - UV);
	float guard = smoothstep(0.0, 0.031, min(panel_edge.x, panel_edge.y));
	float aperture_alpha = 1.0 - smoothstep(1.0 - aperture_feather, 1.0, distance_to_edge);
	COLOR.a *= opacity * guard * aperture_alpha;
}
