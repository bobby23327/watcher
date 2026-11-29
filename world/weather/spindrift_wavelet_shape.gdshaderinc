uniform sampler2DArray wavelet_lace : source_color, repeat_disable, filter_linear_mipmap;

const int WAVELET_BEADS = 3;
const float WAVELET_LACE_LAYERS[3] = {6.0, 9.0, 11.0};
const float WAVELET_LACE_ROOTS[3] = {0.69, 0.98, 0.76};

float wavelet_beads(vec3 origin, vec3 direction, out float first, out vec3 normal) {
	first = -1.0;
	normal = vec3(0.0, 1.0, 0.0);
	float coverage = 0.0;
	for (int i = 0; i < WAVELET_BEADS; i++) {
		float angle = TAU * (seed + float(i) / float(WAVELET_BEADS));
		float variation = fract(seed + float(i) * 0.618);
		float age = clamp((life - 0.13 * variation) * 1.15, 0.0, 1.0);
		float drift = mix(0.33, 0.86, variation) * age;
		float lift = 4.0 * age * (1.0 - age) * mix(0.35, 0.84, variation);
		vec3 center = vec3(cos(angle) * drift, lift, sin(angle) * drift + 0.13 * age);
		float radius = mix(0.063, 0.115, variation) * smoothstep(0.0, 0.12, age) * (1.0 - 0.4 * age);
		if (radius <= 0.0) continue;
		intersect_bead(origin, direction, vec4(center, radius), first, normal, coverage);
	}
	return coverage;
}

float tongue_depth(vec3 origin, vec3 ray, float bend, float lean) {
	// Solve z = bend * x² + lean * y for the near face of the curled water film.
	float a = bend * ray.x * ray.x;
	float b = 2.0 * bend * origin.x * ray.x + lean * ray.y - ray.z;
	float c = bend * origin.x * origin.x + lean * origin.y - origin.z;
	if (abs(a) < 0.001) return abs(b) < 0.001 ? -1.0 : -c / b;
	float disc = b * b - 4.0 * a * c;
	if (disc <= 0.0) return -1.0;
	float near = (-b - sqrt(disc)) / (2.0 * a);
	return near > 0.0 ? near : (-b + sqrt(disc)) / (2.0 * a);
}

float wavelet_tongue(vec3 origin, vec3 direction, float strength, out float first, out vec3 normal) {
	float bend = mix(0.32, 0.63, seed);
	float lean = mix(0.17, 0.88, life);
	first = tongue_depth(origin, direction, bend, lean);
	vec3 hit = origin + direction * max(0.0, first);
	normal = normalize(vec3(-2.0 * bend * hit.x, -lean, 1.0));
	const vec2 TONGUE_AGE = vec2(0.10, 0.66);
	float sweep = clamp(life / TONGUE_AGE.y, 0.0, 1.0);
	float lift = 0.17 + 0.55 * 4.0 * sweep * (1.0 - sweep);
	float shear = (seed - 0.5) * 0.45 * hit.y;
	vec2 patch = vec2((hit.x - shear) / mix(0.61, 0.98, sweep), (hit.y + 0.10) / lift);
	if (first <= 0.0 || abs(patch.x) >= 1.0 || patch.y <= 0.0 || patch.y >= 1.0) return 0.0;
	int variant = min(2, int(seed * 3.0));
	vec2 uv = vec2(0.5 + 0.48 * patch.x, mix(WAVELET_LACE_ROOTS[variant], 0.025, patch.y));
	vec4 lace = texture(wavelet_lace, vec3(uv, WAVELET_LACE_LAYERS[variant]));
	float facing = abs(dot(normal, normalize(direction)));
	float edges = smoothstep(0.0, 0.18, patch.y) * (1.0 - smoothstep(0.81, 1.0, abs(patch.x)));
	float age = smoothstep(0.0, TONGUE_AGE.x, life) * (1.0 - smoothstep(0.34, TONGUE_AGE.y, life));
	float weight = smoothstep(WAVELET_TONGUE_STRENGTH.x, WAVELET_TONGUE_STRENGTH.y, strength);
	return lace.a * mix(0.32, 0.77, lace.g) * edges * age * weight * smoothstep(0.05, 0.30, facing);
}

float wavelet_surface(vec3 origin, vec3 direction, float strength, out float first, out vec3 normal, out bool film) {
	float coverage = wavelet_beads(origin, direction, first, normal);
	film = false;
	if (strength <= WAVELET_TONGUE_STRENGTH.x || life >= 0.66) return coverage;
	float film_depth;
	vec3 film_normal;
	float wet = wavelet_tongue(origin, direction, strength, film_depth, film_normal);
	if (wet <= 0.0 || (first > 0.0 && first < film_depth)) return coverage;
	first = film_depth;
	normal = dot(film_normal, direction) > 0.0 ? -film_normal : film_normal;
	film = true;
	return wet;
}
