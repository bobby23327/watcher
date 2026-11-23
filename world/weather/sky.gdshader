shader_type sky;
render_mode use_quarter_res_pass;

#include "res://world/weather/horizon_light.gdshaderinc"

uniform sampler2D vapor : repeat_enable, filter_linear_mipmap;
uniform sampler3D billows : repeat_enable, filter_linear;
uniform float squall = 0.0;
uniform float anomaly = 0.0;
uniform float lightning = 0.0;
uniform float cloud_clock = 0.0;

const float EARTH_RADIUS_KM = 6371.0;
const float CLOUD_BASE_KM = 1.15;
const float SQUALL_BASE_KM = 0.65;
const float CLOUD_TOP_KM = 4.25;
const float CIRRUS_ALTITUDE_KM = 8.0;
const float CLOUD_RANGE_KM = 112.0;
const float EXTINCTION_PER_KM = 21.0;
const float FAIR_HAZE_PER_KM = 0.019;
const float STORM_HAZE_PER_KM = 0.070;
const int MIN_CLOUD_STEPS = 24;
const int MAX_CLOUD_STEPS = 88;
const float CLOUD_STEP_KM = 0.16;
const vec2 WIND_KM_PER_SECOND = vec2(0.010, -0.0035);
const float SUN_RADIUS_RAD = 0.00465;
const float MOON_RADIUS_RAD = 0.00452;

#include "res://world/weather/cloud_volume.gdshaderinc"

float cloud_base_km() {
	return mix(CLOUD_BASE_KM, SQUALL_BASE_KM, squall);
}

float cloud_height(float altitude_km) {
	float base_km = cloud_base_km();
	return (altitude_km - base_km) / (CLOUD_TOP_KM - base_km);
}

float cloud_density(vec3 p) {
	float height = cloud_height(p.y);
	if (height <= 0.0 || height >= 1.0) { return 0.0; }
	vec2 weather_uv = p.xz * vec2(0.014, 0.019) + vec2(0.31, 0.63);
	float banks = smoothstep(0.32, 0.72, textureLod(vapor, weather_uv, 0.0).r);
	float sea_break = 1.0 - smoothstep(2.0, 7.0, length(p.xz - vec2(1.4, 2.9)));
	float coverage = 0.68 * banks - 0.27 * sea_break * (1.0 - squall);
	vec3 volume_uv = wind_sheared_shape(p, height) * vec3(0.117, 0.138, 0.14);
	float billow = textureLod(billows, volume_uv, 0.0).r;
	float shape = coverage + 0.98 * billow - 0.83 + 0.18 * squall - 0.065 * anomaly;
	float cap = (0.53 + 0.32 * anomaly) * height * height;
	float base = smoothstep(0.01, 0.13, height + (0.065 + 0.34 * squall) * (billow - 0.5));
	return max(shape - cap, 0.0) * 1.8 * base * (1.0 - smoothstep(0.83, 1.0, height));
}

vec3 scatter_cloud(vec3 p, vec3 source, float density, vec3 direct, vec3 ambient) {
	float nearby = cloud_density(p + source * 0.25);
	float overhead = cloud_density(p + source * 1.12);
	float optical_depth = 3.4 * density + 11.0 * nearby + 14.0 * overhead;
	float incident = 0.89 * exp(-optical_depth) + 0.11 * exp(-0.24 * optical_depth);
	float height = clamp(cloud_height(p.y), 0.0, 1.0);
	float sky_fill = 0.38 + 0.62 * height + 0.33 * exp(-3.5 * density);
	return ambient * sky_fill + direct * incident;
}

vec3 cloud_beam(float facing) {
	float dusk = twilight();
	vec3 sun = mix(vec3(1.36, 1.29, 1.13), vec3(1.74, 0.67, 0.24), dusk);
	float sun_visible = smoothstep(-0.12, 0.07, solar_direction.y);
	vec3 beam = sun * sun_visible + vec3(0.054, 0.073, 0.099) * (1.0 - smoothstep(-0.30, -0.12, solar_direction.y));
	return beam * (0.81 + 0.92 * pow(max(facing, 0.0), 8.0)) * (1.0 - 0.51 * squall);
}

vec4 integrate_clouds(vec3 eye_km, vec3 ray, float entry, float span, float offset) {
	int steps = int(clamp(ceil(span / CLOUD_STEP_KM), float(MIN_CLOUD_STEPS), float(MAX_CLOUD_STEPS)));
	float stretch = max(0.0, 1.0 - CLOUD_STEP_KM * float(steps) / span);
	vec2 drift = WIND_KM_PER_SECOND * cloud_clock;
	vec3 source = solar_direction.y > -0.12 ? solar_direction : -solar_direction;
	vec3 direct = cloud_beam(dot(ray, source));
	vec3 ambient = mix(vec3(0.009, 0.016, 0.031), vec3(0.145, 0.19, 0.27), sky_daylight());
	ambient = ambient * (1.0 - 0.50 * squall) + vec3(0.83, 0.96, 1.20) * lightning;
	vec3 haze = horizon_light(ray, squall, anomaly);
	vec4 layer = vec4(0.0);
	for (int i = 0; i < steps; i++) {
		vec2 interval = cloud_step_interval(i, steps, span, stretch);
		float distance_km = entry + mix(interval.x, interval.y, offset);
		float step_km = interval.y - interval.x;
		vec3 p = cloud_sample_position(eye_km, ray, distance_km, drift);
		float density = erode_cloud_edge(p, drift, cloud_density(p));
		if (density <= 0.0) { continue; }
		float visibility = exp(-distance_km * mix(FAIR_HAZE_PER_KM, STORM_HAZE_PER_KM, squall));
		vec3 lit = scatter_cloud(p, source, density, direct, ambient);
		float opacity = 1.0 - exp(-density * EXTINCTION_PER_KM * step_km);
		layer += vec4(mix(haze, lit, visibility), 1.0) * (opacity * (1.0 - layer.a));
		if (layer.a > 0.992) { break; }
	}
	return layer;
}

vec4 low_clouds(vec3 eye_km, vec3 ray, vec2 pixel) {
	float base_km = cloud_base_km();
	vec2 segment = cloud_ray_segment(eye_km, ray, vec2(base_km, CLOUD_TOP_KM));
	if (segment.y <= segment.x) { return vec4(0.0); }
	// Stratifying along the view ray breaks up terraces on sunlit silhouettes.
	float offset = fract(52.9829189 * fract(dot(floor(pixel), vec2(0.06711056, 0.00583715))));
	float horizon_fade = 1.0 - smoothstep(0.75 * CLOUD_RANGE_KM, CLOUD_RANGE_KM, segment.x);
	return integrate_clouds(eye_km, ray, segment.x, segment.y - segment.x, offset) * horizon_fade;
}

float rain_shaft(vec3 eye_km, vec3 ray, float distance_km) {
	vec3 point = cloud_sample_position(eye_km, ray, distance_km, WIND_KM_PER_SECOND * cloud_clock);
	float height = point.y;
	vec2 falling = point.xz;
	falling += vec2(0.8, -0.35) * height;
	float overhead = cloud_density(vec3(falling.x, SQUALL_BASE_KM + 0.47, falling.y));
	return smoothstep(0.04, 0.33, overhead) * (1.0 - smoothstep(0.42, 1.55, height));
}

vec4 storm_curtain(vec3 eye_km, vec3 ray) {
	if (squall <= 0.0 || ray.y <= 0.0 || ray.y > 0.16) { return vec4(0.0); }
	float rain = 0.47 * rain_shaft(eye_km, ray, 10.0) + 0.29 * rain_shaft(eye_km, ray, 23.0);
	float opacity = squall * rain * smoothstep(0.0, 0.016, ray.y);
	vec3 color = horizon_light(ray, squall, anomaly) * vec3(0.54, 0.62, 0.70);
	return vec4(color * opacity, opacity);
}

float cirrus_veil(vec3 eye_km, vec3 ray) {
	if (ray.y <= 0.025) { return 0.0; }
	vec2 shell = cloud_shell_roots(eye_km, ray, CIRRUS_ALTITUDE_KM);
	if (shell.y <= 0.0) { return 0.0; }
	vec2 high = eye_km.xz + ray.xz * (shell.x > 0.0 ? shell.x : shell.y);
	high -= WIND_KM_PER_SECOND * cloud_clock * 1.9;
	vec2 uv = vec2(dot(high, vec2(0.89, 0.45)), dot(high, vec2(-0.45, 0.89)));
	float flow = textureLod(vapor, uv * 0.012 + 0.27, 0.0).r;
	uv.y += flow * 4.2;
	float fibers = textureLod(vapor, uv * vec2(0.025, 0.13), 0.0).r;
	float filaments = textureLod(vapor, uv * vec2(0.043, 0.45) + flow * 0.12, 0.0).r;
	return smoothstep(0.40, 0.73, flow) * smoothstep(0.33, 0.74, fibers * 0.68 + filaments * 0.32) * smoothstep(0.025, 0.17, ray.y);
}

float night_stars(vec3 ray) {
	vec3 cell = ray * 184.0;
	vec3 seed = fract(floor(cell) * vec3(0.1031, 0.1030, 0.0973));
	seed += dot(seed, seed.yxz + 33.33);
	vec3 star = fract((seed.xxy + seed.yzz) * seed.zyx);
	float radius = length(fract(cell) - (0.22 + 0.56 * star));
	return (1.0 - smoothstep(0.035, 0.21, radius)) * smoothstep(0.87, 0.98, star.z);
}

vec3 atmosphere(vec3 ray) {
	float day = sky_daylight();
	vec3 zenith = mix(vec3(0.0028, 0.006, 0.017), vec3(0.035, 0.12, 0.28), day);
	zenith = mix(zenith, vec3(0.09, 0.125, 0.16) * (0.12 + 0.88 * day), squall * 0.85);
	zenith = mix(zenith, vec3(0.091, 0.173, 0.19) * (0.10 + 0.90 * day), anomaly * 0.79);
	return mix(zenith, horizon_light(ray, squall, anomaly), exp(-max(ray.y, 0.0) * 6.4));
}

vec3 celestial_light(vec3 ray, vec3 sun_color) {
	float sun_angle = length(ray - solar_direction);
	float moon_angle = length(ray + solar_direction);
	float above_sea = smoothstep(-0.004, 0.012, ray.y);
	float aureole = exp(-sun_angle * 12.0) * 0.50 + exp(-sun_angle * 2.6) * 0.10;
	float sun = 1.0 - smoothstep(0.78 * SUN_RADIUS_RAD, 1.12 * SUN_RADIUS_RAD, sun_angle);
	float moon = 1.0 - smoothstep(0.78 * MOON_RADIUS_RAD, 1.12 * MOON_RADIUS_RAD, moon_angle);
	vec3 sunlight = sun_color * (8.0 * sun + sky_daylight() * aureole);
	vec3 moonlight = vec3(0.70, 0.82, 1.0) * (1.1 * moon + 0.048 * exp(-moon_angle * 11.0));
	return above_sea * (sunlight + moonlight);
}

vec3 clear_sky(vec3 eye_km, vec3 ray) {
	float day = sky_daylight();
	vec3 sun_color = mix(vec3(1.0, 0.90, 0.73), vec3(1.0, 0.49, 0.21), twilight());
	vec3 air = atmosphere(ray) + celestial_light(ray, sun_color);
	float darkness = 1.0 - smoothstep(-0.28, -0.095, solar_direction.y);
	if (darkness > 0.0) {
		air += vec3(0.53, 0.65, 0.82) * night_stars(ray) * darkness * smoothstep(0.07, 0.40, ray.y);
	}
	float veil = cirrus_veil(eye_km, ray) * (0.26 - 0.12 * squall);
	vec3 ice = mix(vec3(0.033, 0.047, 0.072), vec3(0.79, 0.84, 0.88), day);
	ice += sun_color * twilight() * max(dot(ray, solar_direction), 0.0) * 0.45;
	return mix(air, ice, veil);
}

void sky() {
	vec3 eye_km = POSITION * KM_PER_METRE;
	if (AT_QUARTER_RES_PASS) {
		vec4 clouds = low_clouds(eye_km, EYEDIR, FRAGCOORD.xy);
		vec4 curtain = storm_curtain(eye_km, EYEDIR);
		clouds = curtain + clouds * (1.0 - curtain.a);
		COLOR = clouds.rgb;
		ALPHA = clouds.a;
	} else {
		COLOR = QUARTER_RES_COLOR.rgb + clear_sky(eye_km, EYEDIR) * (1.0 - QUARTER_RES_COLOR.a);
	}
}
