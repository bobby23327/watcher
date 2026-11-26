shader_type canvas_item;
render_mode unshaded, blend_premul_alpha;

uniform sampler2D splash_atlas : source_color, filter_linear, repeat_disable;
uniform vec2 sweep_direction = vec2(0.0, -1.0);
uniform float viewport_aspect = 1.7778;
uniform float pulse_age = 0.0;
uniform float impact = 0.0;
uniform float variation = 0.0;
uniform float illumination = 1.0;

const vec2 FOAM = vec2(0.0, 0.0);
const vec2 MIST = vec2(1.0, 0.0);
const vec2 STREAKS = vec2(0.0, 1.0);
const vec2 DROPS = vec2(1.0, 1.0);

vec4 sprite(vec2 tile, vec2 point) {
	if (any(lessThan(point, vec2(0.0))) || any(greaterThan(point, vec2(1.0)))) {
		return vec4(0.0);
	}
	vec4 sample_color = texture(splash_atlas, (tile + mix(vec2(0.008), vec2(0.992), point)) * 0.5);
	vec2 border = min(point, 1.0 - point);
	sample_color.a = smoothstep(0.04, 0.98, sample_color.a)
		* smoothstep(0.02, 0.08, min(border.x, border.y));
	return sample_color;
}

vec2 sweep_space(vec2 uv) {
	vec2 bounds = vec2(viewport_aspect, 1.0);
	vec2 p = (uv - 0.5) * bounds;
	vec2 tangent = vec2(-sweep_direction.y, sweep_direction.x);
	return vec2(dot(p, tangent) / dot(abs(tangent), bounds),
		dot(p, sweep_direction) / dot(abs(sweep_direction), bounds));
}

vec4 layer(vec4 sample_color, vec3 shade, float density) {
	float grain = dot(sample_color.rgb, vec3(0.26, 0.60, 0.14));
	float alpha = sample_color.a * density;
	return vec4(shade * mix(0.58, 1.0, grain) * alpha, alpha);
}

vec4 over(vec4 background, vec4 foreground) {
	return foreground + background * (1.0 - foreground.a);
}

vec4 airborne(vec2 p, float age, float offset) {
	float reach = mix(-0.57, 0.57, smoothstep(0.0, 0.52, age));
	float drift = age * 0.10;
	vec2 mist_uv = vec2(0.5 + p.x * 0.67 + offset * 0.11 + drift,
		0.5 - (p.y - reach + 0.09) * 0.91);
	float haze = smoothstep(0.01, 0.14, age) * (1.0 - smoothstep(0.28, 0.74, age));
	return layer(sprite(MIST, mist_uv), vec3(0.53, 0.68, 0.72), haze * 0.52 * impact);
}

vec4 broken_sheet(vec2 p, float age, float offset) {
	float front = mix(-0.66, 0.56, smoothstep(0.0, 0.43, age));
	float fold = p.y - front + 0.10 * p.x * offset;
	vec2 foam_uv = vec2(0.5 + (p.x + 0.14 * fold) * 0.74 + offset * 0.13, 0.48 - fold * 1.34);
	vec2 curl_uv = vec2(1.0 - foam_uv.x + offset * 0.1, foam_uv.y * 1.2 - 0.19);
	float crash = smoothstep(0.0, 0.09, age) * (1.0 - smoothstep(0.21, 0.52, age));
	vec4 curl = layer(sprite(FOAM, curl_uv), vec3(0.58, 0.72, 0.76), crash * impact * 0.61);
	vec4 foam = layer(sprite(FOAM, foam_uv), vec3(0.87, 0.94, 0.95), crash * impact * 0.96);
	return over(curl, foam);
}

vec4 flying_drops(vec2 p, float age, float offset) {
	float fling = mix(-0.61, 0.77, smoothstep(0.02, 0.49, age));
	vec2 streak_uv = vec2(0.5 + p.x * 0.82 + offset * 0.17, 0.5 - (p.y - fling) * 1.15);
	float burst = smoothstep(0.02, 0.12, age) * (1.0 - smoothstep(0.32, 0.65, age));
	return layer(sprite(STREAKS, streak_uv), vec3(0.78, 0.87, 0.89), burst * impact * 0.87);
}

vec4 glass_drops(vec2 point, float opacity) {
	vec4 drops = sprite(DROPS, point);
	float light = dot(drops.rgb, vec3(0.26, 0.60, 0.14));
	float alpha = drops.a * mix(0.27, 0.84, smoothstep(0.42, 0.94, light)) * opacity;
	return vec4(vec3(0.66, 0.79, 0.82) * alpha, alpha);
}

vec4 runoff(vec2 uv, float age, float offset) {
	float fall = max(age - 0.2, 0.0);
	vec2 glass = uv - vec2(0.0, fall * fall * 0.39);
	vec2 scale = vec2(viewport_aspect, mix(1.04, 0.86, fall));
	vec2 anchor_shift = vec2(offset * 0.19, offset * 0.15);
	vec2 left = (glass - vec2(0.2, 0.34) - anchor_shift) * scale / 0.45 + 0.5;
	vec2 right = (glass - vec2(0.78, 0.49) + anchor_shift) * scale / 0.59;
	vec2 middle = (glass - vec2(0.48, 0.27) + anchor_shift) * scale / 0.23 + 0.5;
	right = mat2(vec2(0.88, 0.48), vec2(-0.48, 0.88)) * right + 0.5;
	float wet = smoothstep(0.08, 0.27, age) * (1.0 - smoothstep(0.43, 1.12, age));
	float strength = wet * impact;
	vec4 near_drop = glass_drops(left, strength);
	vec4 far_drop = glass_drops(vec2(1.0 - right.x, right.y), strength * 0.93);
	vec4 fine_drop = glass_drops(vec2(middle.y, 1.0 - middle.x), strength * 0.56);
	return over(over(near_drop, far_drop), fine_drop);
}

void fragment() {
	float offset = variation - 0.5;
	vec4 splash = vec4(0.0);
	if (pulse_age < 0.74) {
		vec2 p = sweep_space(UV);
		splash = airborne(p, pulse_age, offset);
		if (pulse_age < 0.52) splash = over(splash, broken_sheet(p, pulse_age, offset));
		if (pulse_age < 0.65) splash = over(splash, flying_drops(p, pulse_age, offset));
	}
	COLOR = over(splash, runoff(UV, pulse_age, offset));
	COLOR.rgb *= illumination;
}
