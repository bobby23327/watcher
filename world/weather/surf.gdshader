shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never;

uniform sampler2D spray_noise : repeat_enable, filter_linear_mipmap;
uniform vec2 ocean_wind = vec2(0.8105, -0.5858);
uniform float wave_clock;
uniform float squall;
uniform float activity = 1.0;
const int IMPACT_SITES = 36;
uniform vec2 shore_waterlines[IMPACT_SITES];
uniform vec2 observation_period = vec2(0.0, 1.0);
uniform int sheets_per_impact = 14;
const float GRAVITY_MPS2 = 9.81;
const float SHEET_SPREAD_SECONDS = 0.22;
varying float mist_opacity;
varying float age;
varying float seed;
varying float mist_fraction;

float sheet_hash(float value) {
	return fract(sin(value) * 4375.83);
}

vec3 spray_position(vec3 toe, vec2 outward, vec2 levels, float launch, float flight, float elevation, out float exposed) {
	float speed = launch * mix(0.68, 1.06, seed);
	float apex = max(0.0, speed * flight - 0.5 * GRAVITY_MPS2 * flight * flight);
	float bottom = mix(levels.y - 0.16, levels.x + 0.46 * apex, mist_fraction * age);
	float top = levels.x + apex + 0.16;
	exposed = smoothstep(-0.16, 0.26, top - levels.y);
	toe.y = mix(bottom, max(bottom, top), elevation);
	vec2 tangent = vec2(-outward.y, outward.x);
	vec2 rebound = outward * (0.22 + 0.62 * seed) + tangent * (sheet_hash(seed * 73.5) - 0.5);
	toe.xz += rebound * flight * speed * 0.38 * mix(0.3, 1.0, elevation);
	toe.xz += ocean_wind * flight * flight * mix(0.25, 1.95, squall) * (0.35 + mist_fraction) * elevation;
	return toe;
}

void vertex() {
	float launch = INSTANCE_CUSTOM.b;
	float birth = INSTANCE_CUSTOM.r;
	seed = fract(INSTANCE_CUSTOM.a + sheet_hash(floor(birth * 16.0) + INSTANCE_CUSTOM.a * 47.1));
	mist_fraction = smoothstep(0.45, 0.92, seed);
	float delay = SHEET_SPREAD_SECONDS * seed;
	float flight = max(0.0, wave_clock - birth - delay);
	float lifetime = max(0.02, 2.0 * launch * mix(0.68, 1.06, seed) / GRAVITY_MPS2);
	age = clamp(flight / lifetime, 0.0, 1.0);
	float fade = smoothstep(0.0, 0.12, age) * (1.0 - smoothstep(0.43, 0.98, age));
	mist_opacity = activity * fade * smoothstep(0.0, 3.0, launch);
	float elevation = VERTEX.y + 0.5;
	vec3 toe = MODEL_MATRIX[3].xyz;
	vec2 outward = normalize(MODEL_MATRIX[2].xz);
	vec2 observations = shore_waterlines[INSTANCE_ID / sheets_per_impact];
	float blend = clamp((wave_clock - observation_period.x) / max(0.001, observation_period.y), 0.0, 1.0);
	float waterline = mix(observations.x, observations.y, blend);
	float exposed;
	vec3 plume = spray_position(toe, outward, vec2(INSTANCE_CUSTOM.g, waterline), launch, min(flight, lifetime), elevation, exposed);
	mist_opacity *= exposed;
	vec4 view_point = VIEW_MATRIX * vec4(plume, 1.0);
	float width = mix(0.34, 0.92, seed) + launch * 0.18 * sin(PI * age) + age * mist_fraction;
	view_point.x += VERTEX.x * width * mix(0.64, 1.45, elevation);
	VERTEX = view_point.xyz;
	NORMAL = vec3(0.0, 0.50, 0.866);
	POSITION = PROJECTION_MATRIX * view_point;
}

void fragment() {
	vec2 sheet = vec2(UV.x - 0.5, 1.0 - UV.y);
	vec2 offset = vec2(seed * 4.19, seed * 1.23 - age * 0.19);
	float billow = texture(spray_noise, UV * vec2(0.73, 0.88) + offset).r;
	float threads = texture(spray_noise, UV * vec2(2.4, 0.69) + offset * 1.61).r;
	float crown = clamp(0.45 + 0.52 * billow + 0.42 * (threads - 0.5), 0.32, 0.98);
	float width = mix(0.18, 0.38, sheet.y) * (0.73 + 0.53 * billow);
	float side = abs(sheet.x + (billow - 0.5) * 0.24);
	float fan = (1.0 - smoothstep(width * 0.58, width, side)) * (1.0 - smoothstep(crown - 0.23, crown, sheet.y));
	float strands = smoothstep(0.32 + age * 0.13, 0.63 + age * 0.13, threads + 0.16 * (billow - 0.5));
	float foot = smoothstep(0.0, mix(0.045, 0.23, age), sheet.y);
	ALBEDO = mix(vec3(0.31, 0.42, 0.45), vec3(0.69, 0.74, 0.73), billow);
	ROUGHNESS = 0.78;
	ALPHA = fan * foot * mix(strands, 0.50, mist_fraction * 0.48) * mist_opacity * mix(0.76, 0.43, mist_fraction);
}
