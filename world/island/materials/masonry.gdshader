shader_type spatial;
varying vec3 point;
varying float upward;
float hash3(vec3 p) {
	p = fract(p * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}
void vertex() {
	point = VERTEX;
	upward = NORMAL.y;
}
void fragment() {
	float mineral = hash3(floor(point * 16.0));
	float variation = sin(point.x * 2.5 + sin(point.z * 1.7)) * sin(point.z * 1.2 + point.y * 0.47);
	float puddle = smoothstep(0.4, 0.72, variation) * smoothstep(0.73, 0.98, upward);
	ALBEDO = COLOR.rgb * (0.71 + 0.14 * mineral + 0.07 * variation) * (1.0 - puddle * 0.64);
	ROUGHNESS = mix(0.60 + mineral * 0.18, 0.095, puddle);
	SPECULAR = 0.62;
}
