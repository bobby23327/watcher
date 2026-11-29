shader_type canvas_item;
render_mode unshaded, blend_mix;

uniform sampler2D ink_atlas : filter_linear, repeat_enable;
uniform int form : hint_enum("Caption wash", "Left mist", "Peripheral mist") = 0;
uniform float reveal_progress : hint_range(0.0, 1.0) = 1.0;
uniform float ink_opacity : hint_range(0.0, 1.0) = 1.0;
uniform float signal_disturbance : hint_range(0.0, 1.0) = 0.0;
uniform float edge_depth : hint_range(0.01, 0.5) = 0.096887;
uniform vec2 phase = vec2(0.0);
uniform vec2 flow_direction = vec2(1.0, 0.0);
uniform float paper_white : hint_range(0.0, 4.0) = 1.0;
uniform vec4 deep_ink : source_color = vec4(0.043137, 0.074510, 0.094118, 1.0);
uniform vec4 salt_ink : source_color = vec4(0.105882, 0.149020, 0.180392, 1.0);

const int ATLAS_EDGE = 512;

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
	return mist * outer_guard * (0.89 + 0.11 * abs(2.0 * uv.y - 1.0));
}

float peripheral_mist(vec2 uv, float cloud) {
	vec2 inset = min(uv, 1.0 - uv);
	float boundary = edge_depth * (0.82 + 0.17 * cloud);
	vec2 rim = 1.0 - smoothstep(vec2(0.0), vec2(boundary), inset);
	return 0.55 * max(rim.x, rim.y) + 0.29 * rim.x * rim.y;
}

float wash_shape(vec2 uv, float cloud) {
	if (form == 1) {
		return left_mist(uv, cloud);
	}
	if (form == 2) {
		return peripheral_mist(uv, cloud);
	}
	return caption_wash(uv, cloud);
}

void fragment() {
	vec2 pixels = FRAGCOORD.xy;
	vec2 grain_uv = pixels / float(ATLAS_EDGE);
	vec2 drift = phase + flow_direction * dot(UV - 0.5, vec2(0.031, 0.029));
	float rf_ripple = sin(UV.y * 83.0 + phase.x * 91.0);
	vec2 cloud_uv = UV * vec2(0.71, 0.62) + drift;
	cloud_uv.x += 0.014 * signal_disturbance * rf_ripple;
	float cloud = texture(ink_atlas, cloud_uv).r;
	vec2 grain = texture(ink_atlas, grain_uv).gb - 0.5;
	// Fetch the ranks at framebuffer pixels so filtering never blurs the dither.
	ivec2 dither_pixel = ivec2(pixels) % ivec2(ATLAS_EDGE);
	float dither = texelFetch(ink_atlas, dither_pixel, 0).a - 0.5;
	float shape = wash_shape(UV, cloud);
	float reveal = mix(-0.35, 1.29, reveal_progress);
	float tide = smoothstep(-0.15, 0.15, reveal - 0.88 * (1.0 - shape) - 0.28 * (cloud - 0.5));
	float translucence = 0.94 + 0.10 * grain.x + 0.026 * signal_disturbance * rf_ripple;
	float alpha = clamp(shape * ink_opacity * tide * (translucence + dither / 255.0), 0.0, 1.0);
	vec3 pigment = mix(deep_ink.rgb, salt_ink.rgb, 0.24 + 0.40 * cloud + 0.10 * grain.x + 0.09 * grain.y);
	COLOR *= vec4(pigment * paper_white, alpha);
}
