shader_type spatial;
#include "res://world/ecology/structure_age.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"

uniform sampler2D sawn_wood : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
varying vec3 board_normal;

float board_seed(float id) {
	return fract(sin(mod(id, 251.0) * 17.137 + 1.771) * 4153.723);
}

void vertex() {
	board_normal = NORMAL;
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

float growth_rings(float phase) {
	float filter_width = max(fwidth(phase), 0.001);
	return (0.5 + 0.5 * cos(phase)) * (1.0 - smoothstep(0.65, 3.14, filter_width));
}

float end_check(vec2 wood, float id, float side) {
	float from_end = 1.20 - side * wood.x;
	float length_m = 0.12 + 0.34 * board_seed(id + 17.0 * side);
	float reach = 1.0 - smoothstep(0.0, length_m, from_end);
	float split_at = 0.54 * (board_seed(id * 2.0 + side) - 0.5);
	split_at += 0.014 * sin(wood.x * 18.0 + id) + 0.035 * from_end;
	return reach * (1.0 - smoothstep(0.003, 0.006 + 0.022 * reach, abs(wood.y - split_at)));
}

void fragment() {
	float id = floor(UV.y);
	float seed = board_seed(id);
	vec2 wood = vec2(UV.x, fract(UV.y) - 0.5);
	vec2 knot = wood - vec2((seed - 0.5) * 2.9, (board_seed(id + 31.0) - 0.5) * 1.2);
	float eye = dot(knot * vec2(6.0, 7.5), knot * vec2(6.0, 7.5));
	float warp = 0.13 * exp(-eye * 0.55) + 0.024 * sin(wood.x * 2.5 + id);
	float phase = (wood.y + warp) * 116.0 + 1.2 * sin(wood.x * 3.0 + wood.y * 8.0 + id);
	float grain = growth_rings(phase);
	float earlywood = growth_rings(phase * 0.343 + 1.7 * sin(wood.x + id));
	vec3 sawn = texture(sawn_wood, vec2(wood.x * 0.53 + seed, wood.y * 0.46 + seed * 2.7)).rgb;
	float silver = clamp(seed * 0.71 + 0.16 * earlywood, 0.0, 1.0);
	vec3 dry = mix(vec3(0.23, 0.158, 0.104), vec3(0.354, 0.346, 0.306), silver);
	float fissure = smoothstep(0.92, 1.0, grain) * smoothstep(0.32, 0.72, earlywood);
	float end = smoothstep(0.65, 0.94, abs(board_normal.x));
	ALBEDO = dry * (0.61 + 2.4 * sawn) * (1.0 - 0.105 * grain - 0.27 * fissure - 0.48 * exp(-eye * 3.2));
	ALBEDO *= 1.0 - 0.26 * end;
	ALBEDO *= 1.0 - 0.71 * max(end_check(wood, id, 1.0), end_check(wood, id, -1.0));
	float polished = (1.0 - smoothstep(0.30, 0.95, abs(wood.x))) * max(board_normal.y, 0.0);
	ROUGHNESS = 0.91 - 0.14 * polished + 0.035 * grain;
	if (board_normal.y > 0.55) walked_planks(polished, max(fissure, grain * 0.74), ALBEDO, ROUGHNESS);
	NORMAL_MAP = vec3(0.5, 0.5 + 0.105 * sin(phase) * (1.0 - smoothstep(0.6, 3.0, fwidth(phase))), 1.0);
	rain_finish(surface_moisture(rain_face), earlywood, 0.82, ALBEDO, ROUGHNESS);
}
