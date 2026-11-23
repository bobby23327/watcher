shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_back;

#include "res://world/lighting/reflections/planar_water.gdshaderinc"

const float WATER_F0 = 0.0204;
const float SATURATED_STONE_TRANSMISSION = 0.23;
varying vec3 surface_position;

void vertex() {
	surface_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec2 q = UV * 2.0 - 1.0;
	float bank = length(q) + 0.06 * sin(q.y * 8.0 + q.x * 5.0) + 0.035 * cos(q.x * 15.0 - q.y * 4.0);
	float film = 1.0 - smoothstep(0.82, 0.96, bank);
	vec2 p = surface_position.xz;
	vec2 ripples = 0.003 * vec2(sin(p.x * 15.3 + p.y * 7.2 - TIME * 1.6), cos(p.y * 11.7 - p.x * 4.6 - TIME));
	vec3 normal = normalize(vec3(ripples.x, 1.0, ripples.y));
	vec3 to_surface = normalize(surface_position - CAMERA_POSITION_WORLD);
	vec4 mirror = water_mirror(to_surface, normal, surface_position.y, 0.035);
	float fresnel = WATER_F0 + (1.0 - WATER_F0) * pow(1.0 - clamp(dot(normal, -to_surface), 0.0, 1.0), 5.0);
	// Saturated basalt returns less diffuse light as the pore surfaces index-match the water.
	float opacity = 1.0 - (1.0 - fresnel) * SATURATED_STONE_TRANSMISSION;
	ALBEDO = mirror.rgb * (fresnel / opacity);
	ALPHA = mirror.a * film * opacity;
}
