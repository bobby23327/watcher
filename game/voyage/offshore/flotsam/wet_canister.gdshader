shader_type spatial;

uniform sampler2D brass_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
varying vec3 brass;

void vertex() {
	brass = VERTEX;
}

void fragment() {
	vec2 wrap = vec2(atan(brass.z, brass.x) / TAU + 0.5, brass.y * 6.4);
	vec3 pigment = texture(brass_map, wrap * vec2(1.1, 1.7)).rgb;
	float patina = smoothstep(0.15, 0.52, pigment.r - pigment.b);
	vec3 bronze = mix(vec3(0.27, 0.17, 0.077), vec3(0.68, 0.42, 0.15), pigment.r);
	ALBEDO = COLOR.rgb * mix(bronze, vec3(0.35, 0.29, 0.16), patina * 0.26);
	METALLIC = COLOR.a * 0.91;
	ROUGHNESS = 0.30 + patina * 0.21;
	CLEARCOAT = 0.36;
	CLEARCOAT_ROUGHNESS = 0.24;
}
