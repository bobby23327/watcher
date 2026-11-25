#ifndef ROCK_WATERLINE
#define ROCK_WATERLINE
uniform sampler3D rock_waterlines : repeat_disable, filter_linear;
uniform vec4 rock_chart = vec4(0.0);
uniform vec2 rock_slices = vec2(0.0, 1.0);
uniform float rock_lap_activity = 1.0;
const float ROCK_DISTANCE_BAND_M = 2.5;
const float ROCK_RIPPLE_REACH_M = 1.8;

vec3 rock_section(vec2 p, float height) {
	vec2 uv = (p - rock_chart.xy) * rock_chart.zw;
	float layer = (height - rock_slices.x) * rock_slices.y;
	float layers = float(textureSize(rock_waterlines, 0).z);
	if (rock_chart.z <= 0.0 || layer < 0.0 || layer > layers - 1.0 ||
			any(notEqual(uv, clamp(uv, vec2(0.0), vec2(1.0))))) return vec3(ROCK_DISTANCE_BAND_M, 0.0, 0.0);
	vec3 packed = textureLod(rock_waterlines, vec3(uv, (layer + 0.5) / layers), 0.0).rgb;
	return (packed * 2.0 - 1.0) * vec3(ROCK_DISTANCE_BAND_M, 1.0, 1.0);
}

float rock_phase(vec2 p) {
	return dot(p, vec2(0.73, 0.39)) + 0.9 * sin(dot(p, vec2(-0.27, 0.56)));
}

float rock_climb(vec2 p, float d, float clock) {
	return rock_lap_activity * (0.052 + 0.022 * sin(clock * 1.9 + rock_phase(p))) * (1.0 - smoothstep(0.0, 0.55, abs(d)));
}

float rock_breath(float phase, float clock) {
	float cycle = fract(clock / 3.8 + phase / TAU);
	return smoothstep(0.0, 0.19, cycle) * (1.0 - smoothstep(0.19, 1.0, cycle));
}
#endif
