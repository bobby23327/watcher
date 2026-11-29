shader_type spatial;

uniform sampler2D weathered_reflector : source_color, filter_linear_mipmap, hint_default_white;

void fragment() {
	ALBEDO = texture(weathered_reflector, UV).rgb * vec3(0.79, 0.75, 0.63);
	ROUGHNESS = 0.56;
}

void light() {
	float facing = max(dot(NORMAL, LIGHT), 0.0);
	float returned = LIGHT_IS_DIRECTIONAL ? 0.0 : pow(max(dot(VIEW, LIGHT), 0.0), 26.0);
	DIFFUSE_LIGHT += ALBEDO * LIGHT_COLOR * ATTENUATION * facing * (0.318 + returned * 6.0);
}
