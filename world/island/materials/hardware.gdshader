shader_type spatial;
varying vec3 point;
void vertex() {
	point = VERTEX;
}
void fragment() {
	float fleck = fract(sin(dot(floor(point * 26.0), vec3(23.31, 18.27, 9.59))) * 4375.48);
	float rubber = 1.0 - smoothstep(0.041, 0.08, COLOR.r);
	ALBEDO = COLOR.rgb * (0.77 + fleck * 0.23);
	METALLIC = mix(0.64, 0.11, rubber);
	ROUGHNESS = mix(0.54, 0.32, rubber) + fleck * 0.07;
}
