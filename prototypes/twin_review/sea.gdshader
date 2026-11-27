shader_type spatial;

varying vec3 surface_m;

void vertex() {
	surface_m = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec2 p = surface_m.xz;
	float drift = sin(p.x * 0.083 + p.y * 0.045) + 0.4 * sin(p.y * 0.15);
	float a = dot(p, vec2(0.52, 0.28)) + TIME * 0.54 + drift;
	float b = dot(p, vec2(-0.13, 0.75)) - TIME * 0.72 + 1.6 * sin(p.x * 0.13);
	float chop = sin(a + 0.4 * sin(b)) + 0.48 * sin(b * 2.1);
	float distance_m = length(CAMERA_POSITION_WORLD - surface_m);
	float detail = 1.0 - smoothstep(90.0, 350.0, distance_m);
	float ripple = cos(dot(p, vec2(1.85, 1.16)) + b + TIME * 1.27);
	vec3 wave = normalize(vec3(-0.049 * cos(a) + 0.033 * ripple, 1.0, -0.065 * cos(b) - 0.035 * cos(a + b)));
	NORMAL = normalize((VIEW_MATRIX * vec4(mix(vec3(0,1,0), wave, detail), 0)).xyz);
	float glancing = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	ALBEDO = mix(vec3(0.023, 0.079, 0.087), vec3(0.13, 0.22, 0.26), glancing) * (1.0 + 0.065 * chop * detail);
	ROUGHNESS = mix(0.28, 0.40, glancing);
	SPECULAR = 0.58;
}
