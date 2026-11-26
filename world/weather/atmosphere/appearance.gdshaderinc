#include "res://world/weather/atmosphere/optics.gdshaderinc"

uniform int atmosphere_mode : hint_enum("Painted", "Physical") = 0;
uniform bool atmosphere_apparent_disc = false;
uniform bool atmosphere_perceptual_palette = false;
uniform float atmosphere_rain_directionality : hint_range(0.0, 1.0) = 0.0;
uniform sampler2D atmosphere_sky_view : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D atmosphere_aerial : hint_default_black, repeat_disable, filter_linear;

const int ATM_PHYSICAL_MODE = 1;
const float ATM_LOW_SUN_DEGREES = -1.25;
const float ATM_HIGH_SUN_DEGREES = 5.0;
const float ATM_DEGREES_PER_RADIAN = 180.0 / ATM_PI;
const float ATM_FULL_REFRACTION_MIN_DEGREES = -1.0;
const float ATM_FULL_REFRACTION_MAX_DEGREES = 3.0;
const float ATM_ARCMINUTES_PER_DEGREE = 60.0;
const float ATM_REFRACTION_ARCMINUTES = 1.02;
const float ATM_REFRACTION_ALTITUDE_NUMERATOR = 10.3;
const float ATM_REFRACTION_ALTITUDE_OFFSET = 5.11;
const float ATM_MIN_DISC_VERTICAL_SCALE = 0.35;

bool physical_atmosphere() {
	return atmosphere_mode == ATM_PHYSICAL_MODE;
}

vec2 atmosphere_angles(vec3 ray) {
	float horizontal_cosine = dot(ray.xz, solar_direction.xz) / max(length(ray.xz) * length(solar_direction.xz), 0.00001);
	return vec2(acos(clamp(horizontal_cosine, -1.0, 1.0)) / ATM_PI, atmosphere_cosine_to_unit(ray.y));
}

vec3 physical_sky_radiance(vec3 ray) {
	return textureLod(atmosphere_sky_view, atmosphere_table_uv(atmosphere_angles(ray), ATM_SKY_SIZE), 0.0).rgb;
}

vec4 aerial_slice(vec2 angles, float slice) {
	vec2 size = vec2(ATM_AERIAL_ANGLE_SIZE);
	vec2 local_pixel = angles * (size - 1.0) + 0.5;
	local_pixel.y += size.y * slice;
	return textureLod(atmosphere_aerial, local_pixel / (size * vec2(1.0, float(ATM_AERIAL_SLICES))), 0.0);
}

vec4 aerial_perspective(vec3 ray, float distance_km) {
	vec2 angles = atmosphere_angles(ray);
	float position = float(ATM_AERIAL_SLICES - 1) * sqrt(clamp(distance_km / ATM_AERIAL_REACH_KM, 0.0, 1.0));
	float earlier = floor(position);
	float later = min(earlier + 1.0, float(ATM_AERIAL_SLICES - 1));
	return mix(aerial_slice(angles, earlier), aerial_slice(angles, later), fract(position));
}

vec3 receive_aerial_perspective(vec3 radiance, vec3 ray, float distance_km) {
	vec4 air = aerial_perspective(ray, distance_km);
	return radiance * air.a + air.rgb;
}

vec3 antisolar_twilight(vec3 ray, float storm, float calm) {
	float altitude = asin(clamp(solar_direction.y, -1.0, 1.0));
	float nightfall = smoothstep(-0.20, -0.06, altitude) * (1.0 - smoothstep(-0.045, 0.015, altitude));
	if (nightfall <= 0.0) { return vec3(0.0); }
	float horizon = max(asin(clamp(ray.y, -1.0, 1.0)), 0.0);
	float antisolar = smoothstep(0.65, 0.98, -dot(normalize(ray.xz + vec2(0.00001)), normalize(solar_direction.xz)));
	float shadow_edge = max(-0.60 * altitude, 0.01);
	float belt_height = (horizon - shadow_edge - 0.024) / 0.043;
	float belt = exp(-belt_height * belt_height);
	float shadow = (1.0 - smoothstep(shadow_edge - 0.025, shadow_edge + 0.013, horizon)) * smoothstep(0.0, 0.016, horizon);
	float visibility = antisolar * nightfall * (1.0 - storm) * (1.0 - calm);
	return visibility * (belt * vec3(0.12, 0.046, 0.052) - shadow * vec3(0.020, 0.012, 0.002));
}

vec3 rgb_to_palette_lab(vec3 linear) {
	const mat3 to_lms = mat3(vec3(0.41222147, 0.21190350, 0.08830246),
			vec3(0.53633254, 0.68069955, 0.28171884), vec3(0.05144599, 0.10739696, 0.62997870));
	const mat3 to_lab = mat3(vec3(0.21045426, 1.97799850, 0.02590404),
			vec3(0.79361779, -2.42859221, 0.78277177), vec3(-0.00407205, 0.45059371, -0.80867577));
	return to_lab * pow(max(to_lms * linear, vec3(0.0)), vec3(1.0 / 3.0));
}

vec3 palette_lab_to_rgb(vec3 colour) {
	const mat3 to_lms_root = mat3(vec3(1.0), vec3(0.39633778, -0.10556135, -0.08948418),
			vec3(0.21580376, -0.06385417, -1.29148555));
	const mat3 to_rgb = mat3(vec3(4.07674166, -1.26843800, -0.00419609),
			vec3(-3.30771159, 2.60975740, -0.70341861), vec3(0.23096993, -0.34131940, 1.70761470));
	vec3 root = to_lms_root * colour;
	return max(to_rgb * (root * root * root), vec3(0.0));
}

vec3 mix_solar_palette(vec3 a, vec3 b, float weight) {
	if (!atmosphere_perceptual_palette) { return mix(a, b, weight); }
	return palette_lab_to_rgb(mix(rgb_to_palette_lab(a), rgb_to_palette_lab(b), weight));
}

float refracted_solar_elevation(float geometric_radians) {
	float elevation = geometric_radians * ATM_DEGREES_PER_RADIAN;
	float active_range = smoothstep(ATM_LOW_SUN_DEGREES, ATM_FULL_REFRACTION_MIN_DEGREES, elevation)
			* (1.0 - smoothstep(ATM_FULL_REFRACTION_MAX_DEGREES, ATM_HIGH_SUN_DEGREES, elevation));
	float accepted = clamp(elevation, ATM_FULL_REFRACTION_MIN_DEGREES, ATM_HIGH_SUN_DEGREES);
	float adjusted = accepted + ATM_REFRACTION_ALTITUDE_NUMERATOR / (accepted + ATM_REFRACTION_ALTITUDE_OFFSET);
	float denominator = tan(adjusted / ATM_DEGREES_PER_RADIAN);
	return geometric_radians + active_range * ATM_REFRACTION_ARCMINUTES
			/ (ATM_ARCMINUTES_PER_DEGREE * denominator * ATM_DEGREES_PER_RADIAN);
}

float apparent_sun_angle(vec3 ray, float radius) {
	float elevation = asin(clamp(solar_direction.y, -1.0, 1.0));
	if (!atmosphere_apparent_disc || (elevation + radius) * ATM_DEGREES_PER_RADIAN <= ATM_LOW_SUN_DEGREES
			|| (elevation - radius) * ATM_DEGREES_PER_RADIAN >= ATM_HIGH_SUN_DEGREES) { return length(ray - solar_direction); }
	float bottom = refracted_solar_elevation(elevation - radius);
	float top = refracted_solar_elevation(elevation + radius);
	float centre = 0.5 * (bottom + top);
	float half_height = max(ATM_MIN_DISC_VERTICAL_SCALE * radius, 0.5 * (top - bottom));
	vec2 azimuth = normalize(solar_direction.xz);
	float x = atan(dot(ray.xz, vec2(-azimuth.y, azimuth.x)), dot(ray.xz, azimuth)) * cos(centre);
	float y = (asin(clamp(ray.y, -1.0, 1.0)) - centre) * radius / half_height;
	return length(vec2(x, y));
}

float rain_forward_lobe(vec3 ray, vec3 light) {
	const float rain_asymmetry = 0.82;
	float cosine = max(0.0, dot(ray, light));
	float legacy = pow(cosine, 3.0);
	if (atmosphere_rain_directionality == 0.0) { return legacy; }
	float physical = atmosphere_hg(cosine, rain_asymmetry) / atmosphere_hg(1.0, rain_asymmetry);
	return mix(legacy, physical, atmosphere_rain_directionality);
}
