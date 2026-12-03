shader_type canvas_item;
render_mode unshaded;

// Telescope eyepiece over the finished frame: field stop, glass falloff and the optional yellow polarizer.
// It only re-grades the screen texture, so the sea and sky render exactly as they would without the glass.
uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear;
uniform float eye_cup : hint_range(0.0, 1.0) = 0.0;
uniform vec2 field_center = vec2(0.5);
uniform float field_radius = 0.44;
uniform float aspect = 1.7778;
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
const float DEFOCUS_PIXELS = 1.65;
const float DISPERSION_PIXELS = 1.00;
const vec3 CONDENSED_GLASS = vec3(0.32, 0.35, 0.36);

vec3 resolve_glass(vec3 seen, vec2 at, vec2 ray, float radius, vec2 pixel) {
	vec3 resolved = seen;
	if (defocus > 0.0) {
		vec2 tap = pixel * (DEFOCUS_PIXELS * defocus);
		vec3 diffuse = texture(scene, at + vec2(tap.x, 0.0)).rgb + texture(scene, at - vec2(tap.x, 0.0)).rgb
			+ texture(scene, at + vec2(0.0, tap.y)).rgb + texture(scene, at - vec2(0.0, tap.y)).rgb;
		resolved = seen * 0.28 + diffuse * 0.18;
	}
	if (dispersion && radius > 0.58) {
		float fringe = smoothstep(0.58, 0.93, radius) * (1.0 - smoothstep(0.96, 1.0, radius));
		vec2 band = pixel * (ray / radius) * (DISPERSION_PIXELS * fringe);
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

float field_mask(float edge) {
	float stop = 1.0 - smoothstep(0.965, 1.0, edge);
	// Natural vignetting of a small objective darkens the outer field.
	float falloff = mix(1.0, 0.72, smoothstep(0.55, 1.0, edge));
	return stop * falloff;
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
	vec3 seen = texture(scene, SCREEN_UV).rgb;
	vec2 ray = (SCREEN_UV - field_center) * vec2(aspect, 1.0) / field_radius;
	float radius = length(ray);
	vec3 eyepiece = vec3(0.0);
	if (radius < 1.0) {
		vec3 glass = resolve_glass(seen, SCREEN_UV, ray, radius, SCREEN_PIXEL_SIZE);
		glass = mix(glass, polarize(glass), polarizer);
		if (condensation > 0.0) glass = condense(glass, ray, radius);
		eyepiece = glass * field_mask(radius);
	}
	// The player can still see around the eyepiece while raising the telescope.
	COLOR = vec4(mix(seen, eyepiece, eye_cup), 1.0);
}
