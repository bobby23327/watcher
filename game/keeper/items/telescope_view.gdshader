shader_type canvas_item;
render_mode unshaded;

// Telescope eyepiece over the finished frame: field stop, glass falloff and the optional yellow polarizer.
// It only re-grades the screen texture, so the sea and sky render exactly as they would without the glass.
uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear;
uniform float raise : hint_range(0.0, 1.0) = 0.0;
uniform vec2 field_center = vec2(0.5);
uniform float field_radius = 0.44;
uniform float aspect = 1.7778;
uniform float polarizer : hint_range(0.0, 1.0) = 0.0;
// Yellow glass passes most of the green-red band and cuts blue haze.
uniform vec3 filter_tint = vec3(1.0, 0.86, 0.46);
// Sun glints above the knee are pulled down the way a polarizer cuts glare off the water.
uniform float glare_knee = 0.62;
uniform float glare_cut = 0.72;
const vec3 LUMA_WEIGHTS = vec3(0.2126, 0.7152, 0.0722);
const float GLARE_SHOULDER = 6.0;
const float TINT_TRANSITION = 0.38;
const float MIN_TINT_LUMA = 0.0001;

float field_mask(vec2 uv) {
	vec2 offset = (uv - field_center) * vec2(aspect, 1.0);
	float edge = length(offset) / field_radius;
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
	vec3 glass = mix(seen, polarize(seen), polarizer);
	vec3 eyepiece = glass * field_mask(SCREEN_UV);
	// Early in the raise the eye still sees round the tube; the stop closes in as the cap meets the brow.
	COLOR = vec4(mix(seen, eyepiece, smoothstep(0.35, 1.0, raise)), 1.0);
}
