uniform float bank_density = 0.0;
uniform float bank_billows = 0.0;

float fog_bank_density(vec3 point) {
	float edge = 1.0 - smoothstep(0.55, 1.0, length(point.xz));
	float floor_fade = smoothstep(-1.0, -0.73, point.y);
	float crown = 0.88 + 0.12 * sin(point.x * 6.2 + point.z * 3.5 + bank_billows);
	float top = 1.0 - smoothstep(-0.52, crown, point.y);
	float billow = sin(dot(point, vec3(11.1, 5.4, -7.3)) - bank_billows);
	float streak = sin(dot(point, vec3(3.1, -8.2, 8.9)) + bank_billows * 2.0);
	return (0.74 + 0.16 * billow + 0.10 * streak) * edge * floor_fade * top * bank_density;
}

const float FOG_BANK_EXTINCTION = 0.085;
