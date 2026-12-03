shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

// Severity, impact echo, eyelid closure, and reduced motion.
uniform vec4 treatment = vec4(0.0);
uniform vec4 bruise_ink : source_color = vec4(0.40, 0.22, 0.25, 1.0);
uniform vec4 shadow_ink : source_color = vec4(0.13, 0.094, 0.12, 1.0);

float pigment_seed(vec2 cell) {
	vec3 seed = fract(vec3(cell.xyx) * vec3(0.1031, 0.1137, 0.1379));
	seed += dot(seed, seed.yzx + 31.32);
	return fract((seed.x + seed.z) * seed.y);
}

float pigment_strokes(vec2 uv) {
	vec2 marks = vec2(25.0 * uv.x + 10.0 * uv.y, 61.0 * uv.y + 25.0 * uv.x);
	vec2 cell = floor(marks);
	vec2 weight = smoothstep(vec2(0.05), vec2(0.95), fract(marks));
	float lower = mix(pigment_seed(cell), pigment_seed(cell + vec2(1.0, 0.0)), weight.x);
	float upper = mix(pigment_seed(cell + vec2(0.0, 1.0)), pigment_seed(cell + 1.0), weight.x);
	return mix(lower, upper, weight.y);
}

vec4 injured_rim(vec2 uv, float severity, float hit) {
	if (severity <= 0.0) {
		return vec4(0.0);
	}
	vec2 axes = abs(2.0 * uv - 1.0);
	float rim = max(0.98 * axes.x, axes.y) + 0.13 * axes.x * axes.y;
	float loss = sqrt(severity);
	float onset = mix(1.01, 0.67, loss) - 0.03 * hit;
	if (rim <= onset - 0.023) {
		return vec4(0.0);
	}
	float strokes = pigment_strokes(uv);
	float feather = smoothstep(onset, 1.09, rim + 0.046 * (strokes - 0.5));
	float strength = mix(0.22, 0.66, severity) * loss + 0.13 * hit;
	float alpha = feather * strength * mix(0.86, 1.0, strokes);
	vec3 ink = mix(bruise_ink.rgb, shadow_ink.rgb, 0.73 * severity + 0.26 * strokes);
	return vec4(ink * alpha, alpha);
}

float lid_coverage(vec2 uv, float closure) {
	if (closure <= 0.0 || treatment.w > 0.5) {
		return closure;
	}
	float x = 2.0 * uv.x - 1.0;
	float curve = x * x;
	float seam = 0.58 + 0.041 * curve - 0.018 * x;
	float opening = 1.0 - closure;
	float upper_lid = seam - opening * (0.93 - 0.15 * curve);
	float lower_lid = seam + opening * (0.60 - 0.10 * curve);
	float feather = 0.017 + 0.018 * opening;
	float slit = smoothstep(upper_lid - feather, upper_lid + feather, uv.y)
		* (1.0 - smoothstep(lower_lid - feather, lower_lid + feather, uv.y));
	return 1.0 - slit * smoothstep(0.0, 0.054, opening);
}

void fragment() {
	if (treatment.z >= 1.0) {
		COLOR = vec4(0.0, 0.0, 0.0, 1.0);
	} else {
		float lid = lid_coverage(UV, treatment.z);
		vec4 injury = injured_rim(UV, treatment.x, treatment.y) * (1.0 - lid);
		COLOR = vec4(injury.rgb, injury.a + lid);
	}
}
