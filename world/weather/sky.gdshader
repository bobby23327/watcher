shader_type sky;
render_mode use_half_res_pass;

#include "res://world/weather/horizon_light.gdshaderinc"

uniform sampler2D vapor : repeat_enable, filter_linear_mipmap;
uniform sampler3D billows : repeat_enable, filter_linear;
uniform float squall = 0.0;
uniform float anomaly = 0.0;
uniform float lightning = 0.0;
uniform float cloud_clock = 0.0;

const float EARTH_RADIUS_KM = 6371.0;
const float CLOUD_BASE_KM = 1.15;
const float CLOUD_TOP_KM = 4.25;
const float CLOUD_RANGE_KM = 112.0;
const int CLOUD_STEPS = 28;
const vec2 WIND_KM_PER_SECOND = vec2(0.010, -0.0035);
const float SUN_RADIUS_RAD = 0.00465;
const float MOON_RADIUS_RAD = 0.00452;

float shell_distance(float elevation, float height_km) {
	// The conjugate form retains precision when looking straight up.
	float along = EARTH_RADIUS_KM * elevation;
	float shell = height_km * (2.0 * EARTH_RADIUS_KM + height_km);
	return shell / (sqrt(along * along + shell) + along);
}

float cloud_density(vec3 p) {
	float height = (p.y - CLOUD_BASE_KM) / (CLOUD_TOP_KM - CLOUD_BASE_KM);
	vec2 weather_uv = p.xz * vec2(0.014, 0.019) + vec2(0.31, 0.63);
	float banks = smoothstep(0.32, 0.72, textureLod(vapor, weather_uv, 0.0).r);
	float sea_break = 1.0 - smoothstep(2.0, 7.0, length(p.xz - vec2(1.4, 2.9)));
	float coverage = 0.68 * banks - 0.27 * sea_break * (1.0 - squall);
	vec3 volume_uv = p * vec3(0.117, 0.138, 0.14);
	float billow = textureLod(billows, volume_uv, 0.0).r;
	float erosion = textureLod(billows, volume_uv * 3.71 + vec3(0.21, 0.48, 0.07), 0.0).r;
	float shape = coverage + 0.69 * billow + 0.18 * erosion - 0.78 + 0.18 * squall - 0.065 * anomaly;
	float cap = 0.53 * height * height;
	float base = smoothstep(0.01, 0.13, height + 0.065 * (billow - 0.5));
	return max(shape - cap, 0.0) * 1.8 * base * (1.0 - smoothstep(0.83, 1.0, height));
}

vec3 scatter_cloud(vec3 p, vec3 source, float density, vec3 direct, vec3 ambient) {
	float nearby = cloud_density(p + source * 0.32);
	float overhead = cloud_density(p + source * 1.05);
	float optical_depth = 3.0 * density + 10.0 * nearby + 12.0 * overhead;
	float incident = 0.87 * exp(-optical_depth) + 0.13 * exp(-0.22 * optical_depth);
	float height = clamp((p.y - CLOUD_BASE_KM) / (CLOUD_TOP_KM - CLOUD_BASE_KM), 0.0, 1.0);
	return ambient * (0.65 + 0.62 * height) + direct * incident;
}

vec3 cloud_beam(float day, float facing) {
	float dusk = twilight();
	vec3 sun = mix(vec3(1.36, 1.29, 1.13), vec3(1.74, 0.67, 0.24), dusk);
	float sun_visible = smoothstep(-0.12, 0.07, solar_direction.y);
	vec3 beam = sun * sun_visible + vec3(0.054, 0.073, 0.099) * (1.0 - smoothstep(-0.30, -0.12, solar_direction.y));
	return beam * (0.81 + 0.92 * pow(max(facing, 0.0), 8.0)) * (1.0 - 0.51 * squall);
}

vec4 low_clouds(vec3 ray) {
	if (ray.y <= 0.0) { return vec4(0.0); }
	float entry = shell_distance(ray.y, CLOUD_BASE_KM);
	float exit_km = min(shell_distance(ray.y, CLOUD_TOP_KM), CLOUD_RANGE_KM);
	float step_km = max(exit_km - entry, 0.0) / float(CLOUD_STEPS);
	float day = sky_daylight();
	vec3 source = solar_direction.y > -0.12 ? solar_direction : -solar_direction;
	vec3 direct = cloud_beam(day, dot(ray, source));
	vec3 ambient = mix(vec3(0.009, 0.016, 0.031), vec3(0.16, 0.205, 0.285), day);
	ambient *= 1.0 - 0.50 * squall;
	ambient += vec3(0.83, 0.96, 1.20) * lightning;
	vec3 haze = horizon_light(ray, squall, anomaly);
	vec4 layer = vec4(0.0);
	for (int i = 0; i < CLOUD_STEPS; i++) {
		float distance_km = entry + (float(i) + 0.5) * step_km;
		vec3 p = ray * distance_km;
		p.y += dot(p.xz, p.xz) / (2.0 * EARTH_RADIUS_KM);
		p.xz -= WIND_KM_PER_SECOND * cloud_clock;
		float density = cloud_density(p);
		if (density <= 0.0) { continue; }
		float visibility = exp(-distance_km * mix(0.024, 0.080, squall));
		vec3 lit = scatter_cloud(p, source, density, direct, ambient);
		float opacity = 1.0 - exp(-density * 12.0 * step_km);
		layer += vec4(mix(haze, lit, visibility), 1.0) * (opacity * (1.0 - layer.a));
		if (layer.a > 0.992) { break; }
	}
	return layer * smoothstep(0.0, 0.022, ray.y);
}

float cirrus_veil(vec3 ray) {
	vec2 high = ray.xz * shell_distance(max(ray.y, 0.0), 8.0);
	high -= WIND_KM_PER_SECOND * cloud_clock * 1.9;
	vec2 uv = vec2(dot(high, vec2(0.89, 0.45)), dot(high, vec2(-0.45, 0.89)));
	float flow = textureLod(vapor, uv * 0.012 + 0.27, 0.0).r;
	uv.y += flow * 4.2;
	float fibers = textureLod(vapor, uv * vec2(0.025, 0.13), 0.0).r;
	return smoothstep(0.40, 0.73, flow) * smoothstep(0.22, 0.78, fibers) * smoothstep(0.025, 0.17, ray.y);
}

float night_stars(vec3 ray) {
	vec3 cell = ray * 184.0;
	vec3 seed = fract(floor(cell) * vec3(0.1031, 0.1030, 0.0973));
	seed += dot(seed, seed.yxz + 33.33);
	vec3 star = fract((seed.xxy + seed.yzz) * seed.zyx);
	float radius = length(fract(cell) - (0.22 + 0.56 * star));
	return (1.0 - smoothstep(0.035, 0.21, radius)) * smoothstep(0.87, 0.98, star.z);
}

vec3 clear_sky(vec3 ray) {
	float day = sky_daylight();
	float altitude = max(ray.y, 0.0);
	vec3 zenith = mix(vec3(0.0028, 0.006, 0.017), vec3(0.035, 0.12, 0.28), day);
	zenith = mix(zenith, vec3(0.09, 0.125, 0.16) * (0.12 + 0.88 * day), squall * 0.85);
	vec3 air = mix(zenith, horizon_light(ray, squall, anomaly), exp(-altitude * 4.8));
	float sun_angle = length(ray - solar_direction);
	float moon_angle = length(ray + solar_direction);
	float above_sea = smoothstep(-0.004, 0.012, ray.y);
	vec3 sun_color = mix(vec3(1.0, 0.90, 0.73), vec3(1.0, 0.49, 0.21), twilight());
	float aureole = exp(-sun_angle * 12.0) * 0.50 + exp(-sun_angle * 2.6) * 0.10;
	float sun = 1.0 - smoothstep(0.78 * SUN_RADIUS_RAD, 1.12 * SUN_RADIUS_RAD, sun_angle);
	float moon = 1.0 - smoothstep(0.78 * MOON_RADIUS_RAD, 1.12 * MOON_RADIUS_RAD, moon_angle);
	air += above_sea * (sun_color * (8.0 * sun + day * aureole) + vec3(0.70, 0.82, 1.0) * (1.1 * moon + 0.048 * exp(-moon_angle * 11.0)));
	air += vec3(0.53, 0.65, 0.82) * night_stars(ray) * (1.0 - day) * smoothstep(0.07, 0.40, ray.y);
	float veil = cirrus_veil(ray) * (0.40 - 0.22 * squall);
	vec3 ice = mix(vec3(0.033, 0.047, 0.072), vec3(0.79, 0.84, 0.88), day);
	ice += sun_color * twilight() * max(dot(ray, solar_direction), 0.0) * 0.45;
	return mix(air, ice, veil);
}

void sky() {
	if (AT_HALF_RES_PASS) {
		vec4 clouds = low_clouds(EYEDIR);
		COLOR = clouds.rgb;
		ALPHA = clouds.a;
	} else {
		COLOR = HALF_RES_COLOR.rgb + clear_sky(EYEDIR) * (1.0 - HALF_RES_COLOR.a);
	}
}
