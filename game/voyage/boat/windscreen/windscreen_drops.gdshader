shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, fog_disabled, shadows_disabled;

uniform sampler2D opaque_color : hint_screen_texture, filter_linear, repeat_disable;
uniform sampler2D opaque_depth : hint_depth_texture, filter_nearest, repeat_disable;
uniform sampler2D wipe_clearance : filter_linear, repeat_disable;
uniform ivec2 drop_grid;
uniform vec2 pane_size;
uniform vec2 blade_pivot;
uniform vec4 blade_sweep;
uniform vec3 pane_water;
uniform vec2 pane_runoff;
uniform vec3 pane_splash;

varying vec2 pane_point;
varying vec3 drop_state;
varying vec3 pane_x;
varying vec3 pane_y;

vec3 seed_at(float slot) {
	vec3 seed = fract(slot * vec3(0.1031, 0.11369, 0.13787));
	seed += dot(seed, seed.yzx + 19.19);
	return fract((seed.xxy + seed.yzz) * seed.zyx);
}

float blade_clearance(vec2 point) {
	vec2 arm = point - blade_pivot;
	float radius = length(arm);
	if (radius < blade_sweep.z || radius > blade_sweep.w) return 0.0;
	float angle = atan(arm.y, arm.x);
	if (angle < blade_sweep.x || angle > blade_sweep.y) return 0.0;
	float across = (angle - blade_sweep.x) / (blade_sweep.y - blade_sweep.x);
	return textureLod(wipe_clearance, vec2(across, 0.5), 0.0).r;
}

void vertex() {
	vec3 seed = seed_at(float(INSTANCE_ID + 1));
	vec2 cell = vec2(float(INSTANCE_ID % drop_grid.x), float(INSTANCE_ID / drop_grid.x));
	vec2 center = ((cell + mix(vec2(0.16), vec2(0.84), seed.xy)) / vec2(drop_grid) - 0.5) * pane_size;
	float splash = pane_water.y * (1.0 - smoothstep(0.0, max(0.001, pane_splash.z), distance(center, pane_splash.xy)));
	float water = clamp(pane_water.x + splash, 0.0, 1.0);
	float runner = step(0.86, seed.z) * smoothstep(0.12, 0.55, water);
	float travel = fract(pane_water.z * mix(0.30, 0.62, seed.y) + seed.x);
	center += pane_runoff * (travel - 0.5) * 0.20 * runner;
	water *= 1.0 - blade_clearance(center);
	float strength = smoothstep(0.0, 0.24, water - seed.x * 0.75);
	strength *= mix(1.0, smoothstep(0.0, 0.15, travel) * (1.0 - smoothstep(0.78, 1.0, travel)), runner);
	float radius = mix(0.003, 0.011, seed.y * seed.y) * step(0.001, strength);
	pane_point = center + VERTEX.xy * radius * vec2(1.0, 1.0 + 2.1 * runner);
	VERTEX.xy = pane_point;
	drop_state = vec3(strength, runner, seed.z);
	pane_x = normalize(MODELVIEW_NORMAL_MATRIX * vec3(1.0, 0.0, 0.0));
	pane_y = normalize(MODELVIEW_NORMAL_MATRIX * vec3(0.0, 1.0, 0.0));
}

void fragment() {
	vec2 shape = UV * 2.0 - 1.0;
	float radius2 = dot(shape, shape);
	float edge = 1.0 - smoothstep(0.60, 1.0, radius2);
	vec2 margin = pane_size * 0.5 - abs(pane_point);
	float coverage = edge * drop_state.x * smoothstep(0.0, 0.006, min(margin.x, margin.y));
	if (coverage < 0.002) discard;
	vec3 slope = pane_x * shape.x - pane_y * shape.y * mix(1.0, 0.36, drop_state.y);
	vec2 bend = slope.xy * vec2(1.0, -1.0) * (FRONT_FACING ? 1.0 : -1.0);
	vec2 shifted = clamp(SCREEN_UV + bend * (2.3 / VIEWPORT_SIZE), vec2(0.0), vec2(1.0));
	float shifted_depth = textureLod(opaque_depth, shifted, 0.0).r;
	if (shifted_depth > FRAGCOORD.z) shifted = SCREEN_UV;
	vec3 original = textureLod(opaque_color, SCREEN_UV, 0.0).rgb;
	vec3 bent = textureLod(opaque_color, shifted, 0.0).rgb;
	// Add only the bounded refraction difference so transparent water and spray keep their own color.
	vec3 refraction = clamp(bent - original, vec3(-0.085), vec3(0.085));
	float rim = smoothstep(0.35, 0.88, radius2) * smoothstep(0.04, 0.76, -shape.y - shape.x * 0.28);
	float sheen = (0.003 + 0.023 * rim) * mix(0.72, 1.2, drop_state.z);
	ALBEDO = refraction + vec3(0.79, 0.92, 1.0) * sheen;
	ALPHA = 0.72 * coverage;
}
