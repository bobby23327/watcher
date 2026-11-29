shader_type spatial;
render_mode skip_vertex_transform;
#include "res://game/voyage/offshore/flotsam/offshore_riding.gdshaderinc"

uniform sampler2D pigment_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D salt_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
varying float return_tape;

void fragment() {
	vec2 shell = vec2(piece.x, atan(piece.z, piece.y) / TAU + 0.5);
	vec3 pigment = texture(pigment_map, shell * vec2(1.5, 3.0)).rgb;
	float abrasion = texture(salt_map, shell * vec2(3.8, 1.1) + vec2(phase * 0.19, 0.0)).r;
	float scuff = smoothstep(0.39, 0.68, abrasion);
	float soaked = 1.0 - smoothstep(-0.05, 0.088, freeboard);
	float metal = smoothstep(0.55, 0.76, COLOR.a);
	float tape = smoothstep(0.96, 0.99, COLOR.a);
	vec3 finish = COLOR.rgb * mix(0.65 + pigment * 0.45, vec3(0.77 + abrasion * 0.15), metal);
	finish = mix(finish, vec3(0.53, 0.50, 0.39), scuff * 0.30);
	ALBEDO = finish * (1.0 - 0.29 * soaked);
	ROUGHNESS = mix(0.77 - 0.19 * metal, 0.43, soaked);
	return_tape = tape * (1.0 - scuff * 0.57);
	ALPHA = coverage;
	ALPHA_HASH_SCALE = 1.0;
}

void light() {
	float facing = max(dot(NORMAL, LIGHT), 0.0);
	float headlamp = LIGHT_IS_DIRECTIONAL ? 0.0 : pow(max(dot(VIEW, LIGHT), 0.0), 30.0);
	vec3 lit = LIGHT_COLOR * ATTENUATION * facing;
	DIFFUSE_LIGHT += ALBEDO * lit * (0.318 + return_tape * headlamp * 1.25);
	vec3 half_angle = normalize(VIEW + LIGHT);
	SPECULAR_LIGHT += lit * pow(max(dot(NORMAL, half_angle), 0.0), 22.0) * 0.10;
}
