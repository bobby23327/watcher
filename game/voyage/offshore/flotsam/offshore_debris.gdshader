shader_type spatial;
render_mode skip_vertex_transform;
#include "res://game/voyage/offshore/flotsam/offshore_riding.gdshaderinc"

uniform sampler2D pigment_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D salt_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool steel = false;

void fragment() {
	float soaked = 1.0 - smoothstep(-0.07, steel ? 0.28 : 0.13, freeboard);
	vec2 face = vec2(piece.x + piece.z * 0.77, piece.y + piece.z * abs(piece_normal.y));
	vec2 salt_coord = face * vec2(2.9, 1.1) + vec2(phase * 0.37, 0.0);
	vec3 salt = texture(salt_map, salt_coord).rgb;
	if (steel) {
		vec3 paint = COLOR.rgb * (0.60 + 0.52 * texture(pigment_map, face * 1.44).rgb);
		float chips = smoothstep(0.49, 0.71, salt.r * 0.66 + salt.g * 0.19 + COLOR.a * 0.23);
		float scale = smoothstep(0.26, 0.59, salt.r) * exp(-6.0 * abs(freeboard - 0.16));
		vec3 rust = mix(vec3(0.18, 0.059, 0.024), vec3(0.39, 0.174, 0.068), salt.g);
		vec3 aged = mix(paint, rust, chips * 0.69);
		ALBEDO = mix(aged, vec3(0.51, 0.49, 0.42), scale * 0.29) * (1.0 - 0.24 * soaked);
		METALLIC = mix(COLOR.a * 0.66, 0.17, max(chips, scale));
		ROUGHNESS = mix(0.67 + chips * 0.20, 0.37 + chips * 0.21, soaked);
	} else {
		vec2 fibre = vec2(piece.x * 0.56, (piece.z + piece.y * 0.74) * 3.0);
		vec3 timber = texture(pigment_map, fibre + vec2(phase * 0.71, 0.0)).rgb;
		float grain = length(piece.yz + vec2(0.024, -0.012)) * 190.0;
		float rings = mix(sin(grain + sin(piece.z * 31.0) * 1.4), 0.0, smoothstep(0.3, 2.1, fwidth(grain)));
		float end_grain = 1.0 - (0.11 + rings * 0.09) * smoothstep(0.44, 0.93, abs(piece_normal.x));
		ALBEDO = COLOR.rgb * (0.58 + timber * 0.75) * (1.0 - soaked * 0.31) * end_grain;
		ALBEDO = mix(ALBEDO, vec3(0.46, 0.42, 0.34), salt.r * (1.0 - soaked) * 0.22);
		ROUGHNESS = mix(0.83 - timber.r * 0.14, 0.47, soaked);
	}
	ALPHA = coverage;
	ALPHA_HASH_SCALE = 1.0;
}
