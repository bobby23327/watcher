shader_type spatial;
varying vec3 timber;
uniform vec4 wood : source_color = vec4(0.47, 0.37, 0.26, 1);

void vertex() { timber = VERTEX; }
void fragment() {
	float ring = length(timber.yz * vec2(1.7, 0.9) + vec2(0.025, 0.045));
	float fibre = sin(ring * 430.0 + 1.3 * sin(7.0 * timber.x + timber.z * 19.0));
	float wear = smoothstep(0.64, 0.95, fibre);
	ALBEDO = wood.rgb * mix(1.06, 0.72, wear);
	ROUGHNESS = mix(0.56, 0.73, wear);
}
