shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

instance uniform float anomaly : hint_range(0.0, 1.0) = 0.0;
varying vec3 point;
varying vec3 face;

float grain(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float field(vec3 p) {
	vec3 b = floor(p);
	vec3 t = fract(p);
	t = t * t * (3.0 - 2.0 * t);
	vec2 u = vec2(0.0, 1.0);
	float low = mix(mix(grain(b), grain(b + u.yxx), t.x), mix(grain(b + u.xyx), grain(b + u.yyx), t.x), t.y);
	float high = mix(mix(grain(b + u.xxy), grain(b + u.yxy), t.x), mix(grain(b + u.xyy), grain(b + u.yyy), t.x), t.y);
	return mix(low, high, t.z);
}

void vertex() {
	point = VERTEX;
	face = NORMAL;
}

void fragment() {
	float body = field(point * vec3(0.46, 0.39, 0.46));
	float wash = field(point * vec3(1.68, 0.19, 1.68));
	float crystals = field(point * 8.4);
	float strata = abs(fract(point.y * 1.05 + body * 1.05 + point.x * 0.055 + point.z * 0.037) - 0.5);
	float seams = 1.0 - smoothstep(0.02, 0.09, strata);
	float dry = smoothstep(6.5, 17.8, point.y + (body - 0.5) * 7.0 + (wash - 0.5) * 3.0);
	float tide = smoothstep(3.0, 9.5, point.y + (wash - 0.5) * 3.8);
	float up = smoothstep(0.63, 0.91, face.y);
	vec3 wet = vec3(0.0027, 0.007, 0.009);
	vec3 stone = vec3(0.083, 0.104, 0.114);
	vec3 rock = mix(wet, stone, dry * dry) * (0.63 + body * 0.49 + wash * 0.25);
	rock *= (0.80 + COLOR.r * 0.28) * (0.83 + crystals * 0.29) * (1.0 - 0.20 * seams * (1.0 - up));
	rock *= 0.69 + 0.31 * tide;
	float lichen = smoothstep(0.54, 0.79, body * 0.55 + wash * 0.45) * dry * up;
	rock = mix(rock, vec3(0.167, 0.170, 0.101), lichen * 0.72);
	float salt = smoothstep(0.66, 0.79, wash * 0.54 + crystals * 0.46) * dry;
	rock += vec3(0.061, 0.068, 0.064) * salt;
	float film = (0.4 + 0.6 * sin(wash * 10.0 + dot(NORMAL, VIEW) * 4.0)) * anomaly;
	ALBEDO = rock + film * vec3(0.029, 0.006, 0.076);
	METALLIC = 0.12 + (1.0 - dry) * 0.48 + anomaly * 0.20;
	ROUGHNESS = clamp(0.125 + 0.56 * dry + 0.085 * crystals - 0.13 * anomaly, 0.1, 0.9);
	SPECULAR = mix(0.28, 0.49, dry);
}
