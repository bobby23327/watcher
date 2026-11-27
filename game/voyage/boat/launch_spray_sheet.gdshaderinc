uniform sampler2D launch_flow : filter_linear, repeat_disable;
uniform sampler2D launch_positive : filter_linear, repeat_disable;
uniform sampler2D launch_negative : filter_linear, repeat_disable;

const vec2 LAUNCH_ATLAS_TILES = vec2(8.0, 4.0);
const float LAUNCH_FRAME_TEXELS = 128.0;
const float LAUNCH_FRAMES_PER_ROW = 4.0;
const float LAUNCH_LAST_FRAME = 15.0;
const float LAUNCH_FLOW_UV_RANGE = 0.5;

struct LaunchSpraySheet {
	float coverage;
	vec3 positive;
	vec3 negative;
};

vec2 launch_sheet_uv(vec2 local_uv, float frame, float variant) {
	vec2 tile = vec2(variant * LAUNCH_FRAMES_PER_ROW + mod(frame, LAUNCH_FRAMES_PER_ROW),
			floor(frame / LAUNCH_FRAMES_PER_ROW));
	float inset = 0.5 / LAUNCH_FRAME_TEXELS;
	return (tile + clamp(local_uv, vec2(inset), vec2(1.0 - inset))) / LAUNCH_ATLAS_TILES;
}

vec2 launch_sheet_flow(vec2 uv) {
	return (texture(launch_flow, uv).rg - 0.5) * LAUNCH_FLOW_UV_RANGE;
}

LaunchSpraySheet sample_launch_sheet(vec2 uv, float life, float variant) {
	float frame = life * LAUNCH_LAST_FRAME;
	float first = floor(frame);
	float second = min(first + 1.0, LAUNCH_LAST_FRAME);
	float between = fract(frame);
	vec2 a_uv = launch_sheet_uv(uv, first, variant);
	vec2 b_uv = launch_sheet_uv(uv, second, variant);
	a_uv = launch_sheet_uv(uv - launch_sheet_flow(a_uv) * between, first, variant);
	b_uv = launch_sheet_uv(uv + launch_sheet_flow(b_uv) * (1.0 - between), second, variant);
	vec4 a = texture(launch_positive, a_uv);
	vec4 b = texture(launch_positive, b_uv);
	vec2 weight = vec2((1.0 - between) * a.a, between * b.a);
	float coverage = weight.x + weight.y;
	// Empty pixels have no directional response to contribute as a contour crosses the sample.
	weight /= max(coverage, 0.0001);
	vec3 positive = a.rgb * weight.x + b.rgb * weight.y;
	vec3 negative = texture(launch_negative, a_uv).rgb * weight.x + texture(launch_negative, b_uv).rgb * weight.y;
	return LaunchSpraySheet(coverage, positive, negative);
}
