shader_type canvas_item;
render_mode unshaded, blend_mix;

global uniform vec4 u_ui_env_state;
global uniform float u_ui_paper_white;
uniform sampler2D ink_atlas : filter_linear, repeat_enable;
uniform int form : hint_enum("Caption wash", "Left mist", "Peripheral mist", "Reading mist") = 0;
uniform float reveal_progress : hint_range(0.0, 1.0) = 1.0;
uniform float ink_opacity : hint_range(0.0, 1.5) = 1.0;
uniform float signal_disturbance : hint_range(0.0, 1.0) = 0.0;
uniform float edge_depth : hint_range(0.01, 0.5) = 0.096887;
uniform vec2 phase = vec2(0.0);
uniform vec2 flow_direction = vec2(1.0, 0.0);
uniform float paper_white : hint_range(0.0, 4.0) = 1.0;
const int ATLAS_EDGE = 512;
// Oklab coordinates of sRGB #0B1318 and #1B262E. The final blend is linear RGB.
const vec3 DEEP_INK = vec3(0.18116718, -0.00883788, -0.01322006);
const vec3 SALT_INK = vec3(0.26191905, -0.01069973, -0.01867841);

vec3 ink_color(float weight) {
	vec3 lab = mix(DEEP_INK, SALT_INK, weight);
	vec3 roots = vec3(
		dot(lab, vec3(1.0, 0.39633778, 0.21580376)),
		dot(lab, vec3(1.0, -0.10556135, -0.06385417)),
		dot(lab, vec3(1.0, -0.08948418, -1.29148555)));
	vec3 lms = roots * roots * roots;
	return vec3(
		dot(lms, vec3(4.07674166, -3.30771159, 0.23096993)),
		dot(lms, vec3(-1.26843800, 2.60975740, -0.34131940)),
		dot(lms, vec3(-0.00419609, -0.70341861, 1.70761470)));
}

float caption_wash(vec2 uv, float cloud) {
	vec2 p = 2.0 * uv - 1.0;
	float crosswind = p.y + 0.08 * p.x;
	float contour = pow(abs(p.x), 3.6) + crosswind * crosswind;
	float wash = 1.0 - smoothstep(0.27, 1.04, contour + (cloud - 0.5) * 0.21);
	vec2 inset = min(uv, 1.0 - uv);
	return wash * smoothstep(0.0, 0.09, inset.x) * smoothstep(0.0, 0.11, inset.y);
}

float left_mist(vec2 uv, float cloud) {
	float swell = (cloud - 0.5) * 0.29 + 0.032 * sin(uv.y * 11.0);
	float mist = 1.0 - smoothstep(0.37, 0.96, uv.x + swell);
	float outer_guard = 1.0 - smoothstep(0.87, 1.0, uv.x);
	float left = mist * outer_guard * (0.89 + 0.11 * abs(2.0 * uv.y - 1.0));
	float sill = 0.98 * smoothstep(0.70, 0.97, uv.y + swell * 0.16);
	return max(left, sill);
}

float peripheral_mist(vec2 uv, float cloud) {
	vec2 inset = min(uv, 1.0 - uv);
	float boundary = edge_depth * (0.82 + 0.17 * cloud);
	vec2 rim = 1.0 - smoothstep(vec2(0.0), vec2(boundary), inset);
	return 0.55 * max(rim.x, rim.y) + 0.29 * rim.x * rim.y;
}

float reading_mist(vec2 uv, float cloud) {
	vec2 inset = min(uv, 1.0 - uv);
	vec2 margin = vec2(0.085, 0.11) + (cloud - 0.5) * 0.045;
	vec2 coverage = smoothstep(vec2(0.0), margin, inset);
	return coverage.x * coverage.y;
}

float wash_shape(vec2 uv, float cloud) {
	if (form == 1) {
		return left_mist(uv, cloud);
	}
	if (form == 3) {
		return reading_mist(uv, cloud);
	}
	return caption_wash(uv, cloud);
}

float advected_cloud(vec2 uv, float ripple) {
	vec2 drift = flow_direction * dot(uv - 0.5, vec2(0.031, 0.029));
	vec2 swell = uv * vec2(0.71, 0.62) + phase + drift;
	swell.x += 0.014 * signal_disturbance * ripple;
	float current = texture(ink_atlas, swell).r;
	vec2 eddy = vec2(sin(TAU * swell.y), -cos(TAU * swell.x));
	vec2 counterflow = uv * vec2(1.51, 1.29) + phase * 2.0 + vec2(0.37, 0.61) + 0.05 * eddy;
	return mix(current, texture(ink_atlas, counterflow).r, 0.39);
}

// The narrow discovery rim is already masked by geometry. Its single ink sample
// controls edge motion, settling pigment and grain without evaluating the panel wash.
vec4 discovery_rim(vec2 uv) {
	vec2 drift = phase + 0.023 * flow_direction * sin(uv.x * TAU);
	vec3 ink = texture(ink_atlas, uv * vec2(0.74, 0.63) + drift).rgb;
	float shape = peripheral_mist(uv, ink.r);
	float threshold = mix(-0.35, 1.29, reveal_progress);
	float erosion = smoothstep(-0.15, 0.15, threshold - 0.88 * (1.0 - shape) - 0.28 * (ink.r - 0.5));
	float pigment = 0.72 + 0.23 * ink.r + 0.09 * ink.b;
	float alpha = clamp(shape * erosion * ink_opacity * (0.89 + 0.15 * ink.g), 0.0, 1.0);
	return vec4(vec3(0.010, 0.016, 0.021) * pigment, alpha);
}

vec4 sea_ink(vec2 uv, vec2 pixels) {
	vec2 grain_uv = pixels / float(ATLAS_EDGE);
	float rf_ripple = sin(uv.y * 83.0 + phase.x * (14.0 * TAU));
	float cloud = advected_cloud(uv, rf_ripple);
	vec2 grain = texture(ink_atlas, grain_uv).gb - 0.5;
	// Fetch the ranks at framebuffer pixels so filtering never blurs the dither.
	ivec2 dither_pixel = ivec2(pixels) % ivec2(ATLAS_EDGE);
	float dither = texelFetch(ink_atlas, dither_pixel, 0).a - 0.5;
	float shape = wash_shape(uv, cloud);
	float reveal = mix(-0.35, 1.29, reveal_progress);
	float tide = smoothstep(-0.15, 0.15, reveal - 0.88 * (1.0 - shape) - 0.28 * (cloud - 0.5));
	float translucence = 0.94 + 0.10 * grain.x + 0.026 * signal_disturbance * rf_ripple;
	float wash = shape * tide;
	float alpha = clamp(wash * ink_opacity * (translucence + dither / 255.0), 0.0, 1.0);
	float pooling = smoothstep(0.08, 0.31, wash) * (1.0 - smoothstep(0.36, 0.73, wash));
	float tint = 0.24 + 0.40 * cloud + 0.10 * grain.x + 0.09 * grain.y;
	vec3 pigment = ink_color(tint) * (1.0 - 0.39 * pooling);
	float air_blend = clamp(u_ui_env_state.z, 0.0, 1.0);
	pigment *= mix(1.0, 0.94, air_blend);
	return vec4(pigment, alpha);
}

void fragment() {
	vec4 ink;
	if (form == 2) {
		ink = discovery_rim(UV);
	} else {
		ink = sea_ink(UV, FRAGCOORD.xy);
	}
	COLOR *= vec4(ink.rgb * min(paper_white, u_ui_paper_white), ink.a);
}
