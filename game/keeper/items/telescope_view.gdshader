shader_type canvas_item;
render_mode unshaded;

uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear;
uniform float eye_cup : hint_range(0.0, 1.0) = 0.0;
uniform vec2 field_center = vec2(0.5);
uniform vec2 field_extent = vec2(0.2475, 0.44);
uniform vec2 pupil_shift = vec2(0.0);
uniform float polarizer : hint_range(0.0, 1.0) = 0.0;
uniform float defocus : hint_range(0.0, 1.0) = 0.0;
uniform float condensation : hint_range(0.0, 1.0) = 0.0;
uniform bool dispersion = false;
// Yellow glass passes most of the green-red band and cuts blue haze.
uniform vec3 filter_tint = vec3(1.0, 0.86, 0.46);
// Sun glints above the knee are pulled down the way a polarizer cuts glare off the water.
uniform float glare_knee = 0.62;
uniform float glare_cut = 0.72;
const vec3 LUMA_WEIGHTS = vec3(0.2126, 0.7152, 0.0722);
const float GLARE_SHOULDER = 6.0;
const float TINT_TRANSITION = 0.38;
const float MIN_TINT_LUMA = 0.0001;
const float OUTER_CUP = 1.22;
const float EDGE_DISTORTION = 0.016;
const float DEFOCUS_PIXELS = 1.65;
const float DISPERSION_PIXELS = 1.00;
const vec3 CUP_SHADOW = vec3(0.0025, 0.0029, 0.0030);
const vec3 CONDENSED_GLASS = vec3(0.32, 0.35, 0.36);

vec3 resolve_glass(vec3 seen, vec2 at, vec2 direction, float radius, vec2 pixel) {
	vec3 resolved = seen;
	if (defocus > 0.0) {
		vec2 tap = pixel * (DEFOCUS_PIXELS * defocus);
		vec3 diffuse = texture(scene, at + vec2(tap.x, 0.0)).rgb + texture(scene, at - vec2(tap.x, 0.0)).rgb
			+ texture(scene, at + vec2(0.0, tap.y)).rgb + texture(scene, at - vec2(0.0, tap.y)).rgb;
		resolved = seen * 0.28 + diffuse * 0.18;
	}
	if (dispersion && radius > 0.58 && radius < 1.0) {
		float fringe = smoothstep(0.58, 0.93, radius) * (1.0 - smoothstep(0.96, 1.0, radius));
		vec2 band = pixel * direction * (DISPERSION_PIXELS * fringe);
		vec2 split = vec2(texture(scene, at - band).r, texture(scene, at + band).b);
		resolved.rb = mix(resolved.rb, split, 1.0 - defocus);
	}
	return resolved;
}

vec3 condense(vec3 glass, vec2 ray, float radius) {
	float from_breath = smoothstep(-0.42, 0.80, ray.y);
	float at_edge = smoothstep(0.74 - 0.14 * from_breath, 1.0, radius);
	float veil = condensation * at_edge * mix(0.08, 0.25, from_breath);
	return mix(glass, CONDENSED_GLASS, veil);
}

vec3 transmit(vec3 seen, vec2 ray, float radius) {
	// The projected exit pupil moves against the fixed field stop when the eye is off axis.
	float pupil_radius = length(ray - pupil_shift * eye_cup);
	float pupil = 1.0 - 0.80 * smoothstep(0.84, 1.13, pupil_radius);
	float oblique = smoothstep(0.42, 1.0, radius);
	vec3 coating = mix(vec3(1.0), vec3(0.89, 0.97, 0.95), oblique * oblique);
	return seen * coating * (1.0 - 0.18 * oblique) * pupil;
}

vec3 cup_wall(vec3 seen, vec2 direction, float radius) {
	// The recessed black bore, retaining collar and rounded outer lip lie at different depths.
	float bore = smoothstep(0.981, 1.015, radius) * (1.0 - smoothstep(1.027, 1.075, radius));
	float collar = smoothstep(1.060, 1.086, radius) * (1.0 - smoothstep(1.089, 1.103, radius));
	float lip = smoothstep(1.100, 1.153, radius) * (1.0 - smoothstep(1.158, OUTER_CUP, radius));
	float sky_side = 0.30 + 0.70 * smoothstep(-0.72, 0.90, dot(direction, vec2(-0.36, -0.93)));
	float spill = 0.14 + 0.86 * clamp(dot(seen, LUMA_WEIGHTS), 0.0, 1.0);
	vec3 rim = bore * vec3(0.019, 0.029, 0.035) + collar * vec3(0.099, 0.074, 0.043)
		+ lip * vec3(0.050, 0.049, 0.042);
	return CUP_SHADOW + rim * sky_side * spill;
}

vec3 polarize(vec3 color) {
	float luma = dot(color, LUMA_WEIGHTS);
	if (luma <= glare_knee) {
		return color;
	}
	float excess = luma - glare_knee;
	float compressed = glare_knee + excess / (1.0 + excess * glare_cut * GLARE_SHOULDER);
	float warmth = smoothstep(0.0, TINT_TRANSITION, excess);
	vec3 tinted = color * mix(vec3(1.0), filter_tint, warmth);
	// Preserve the shoulder's luminance response as the tint changes.
	return tinted * (compressed / max(dot(tinted, LUMA_WEIGHTS), MIN_TINT_LUMA));
}

void fragment() {
	vec2 offset = SCREEN_UV - field_center;
	vec2 ray = offset / field_extent;
	float radius = length(ray);
	vec3 result = CUP_SHADOW;
	if (radius < OUTER_CUP) {
		vec2 direction = ray / max(radius, 0.0001);
		float curvature = smoothstep(0.36, 0.96, radius) * (1.0 - smoothstep(0.97, 1.001, radius));
		vec2 sample_at = SCREEN_UV + offset * (EDGE_DISTORTION * curvature * curvature * eye_cup);
		vec3 seen = texture(scene, sample_at).rgb;
		vec3 inside = CUP_SHADOW;
		if (radius < 1.001) {
			vec3 glass = resolve_glass(seen, sample_at, direction, radius, SCREEN_PIXEL_SIZE);
			if (polarizer > 0.0) glass = mix(glass, polarize(glass), polarizer);
			if (condensation > 0.0) glass = condense(glass, ray, radius);
			inside = transmit(glass, ray, radius);
		}
		vec3 through_tube = mix(inside, cup_wall(seen, direction, radius), smoothstep(0.969, 1.001, radius));
		result = mix(seen, through_tube, eye_cup);
	} else if (eye_cup < 1.0) {
		result = mix(texture(scene, SCREEN_UV).rgb, CUP_SHADOW, eye_cup);
	}
	COLOR = vec4(result, 1.0);
}
