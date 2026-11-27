shader_type spatial;
render_mode unshaded;
instance uniform bool wick_lit = true;

varying float flame_height;
varying float across_wick;

void vertex() {
	flame_height = clamp((VERTEX.y - 0.070) / 0.050, 0.0, 1.0);
	across_wick = VERTEX.x / 0.011;
	float flutter = sin(TIME * 8.4) + 0.34 * sin(TIME * 19.7);
	float tip = flame_height * flame_height;
	VERTEX.x += 0.0024 * tip * flutter;
	VERTEX.y += 0.0021 * tip * sin(TIME * 11.3 + flutter);
}

void fragment() {
	if (!wick_lit) discard;
	float core = (1.0 - smoothstep(0.18, 0.90, abs(across_wick))) * (1.0 - flame_height);
	vec3 fire = mix(vec3(1.0, 0.20, 0.024), vec3(1.0, 0.83, 0.36), core);
	ALBEDO = fire * (1.52 + 0.14 * sin(8.4 * TIME));
}
