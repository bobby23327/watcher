#ifndef WATCHER_MARITIME_VISIBILITY_MATH
#define WATCHER_MARITIME_VISIBILITY_MATH

const float MARITIME_PHYSICAL_BASE_VISIBILITY_KM = 18.0;
const float MARITIME_LOG_TEN = 2.302585093;
const float MARITIME_BROAD_DENSITY = 0.2;
const float MARITIME_COAST_SCALE_KM = 0.18;
const float MARITIME_COAST_MIN_DELTA = 0.001;
const float MARITIME_SPRAY_SCALE_KM = 0.018;
const vec2 MARITIME_SPRAY_EXTINCTION_RANGE = vec2(0.28, 0.58);
const float MARITIME_SPRAY_EXTINCTION_PER_KM = 0.38;
const vec3 MARITIME_SPRAY_AIRLIGHT_BOOST = vec3(1.16, 1.18, 1.20);
const float MARITIME_MIN_OPTICAL_DEPTH = 0.0001;
const vec2 MARITIME_WALL_DEPTH_KM = vec2(0.1, 1.5);
const vec2 MARITIME_FRONT_VEIL_KM = vec2(-4.5, 7.0);
const float MARITIME_FRONT_VEIL_TOP_KM = 16.0;
const float MARITIME_FRONT_VEIL_EXTINCTION_PER_KM = 0.28;
const vec3 MARITIME_WALL_AIR_TINT = vec3(0.44, 0.55, 0.68);
const float MARITIME_WALL_TOP_KM = 0.18;
const float MARITIME_WALL_EXTINCTION_PER_KM = 0.85;
const float MARITIME_PARALLEL_SLOPE = 0.000001;
const vec2 MARITIME_GAUSS_POINTS = vec2(0.2113248654, 0.7886751346);
const vec2 MARITIME_AIRLIGHT_DIRECT_TWILIGHT = vec2(-0.13, 0.03);
const vec2 MARITIME_AIRLIGHT_LOW_SUN = vec2(0.12, 0.78);
const vec2 MARITIME_AIRLIGHT_WET_EXTINCTION = vec2(0.23, 0.58);
const vec3 MARITIME_SUNWARD_COLOR_OFFSET = vec3(0.24, -0.04, -0.23);
const vec3 MARITIME_ANTISOLAR_COLOR_OFFSET = vec3(-0.18, 0.025, 0.25);

float maritime_exponential_length(float length_km, vec2 heights_km, float scale_km) {
	float low = min(heights_km.x, heights_km.y) / scale_km;
	float high = max(heights_km.x, heights_km.y) / scale_km;
	float delta = high - low;
	if (high <= 0.0) { return length_km; }
	// The exponential difference loses precision for nearly level rays.
	if (delta < MARITIME_COAST_MIN_DELTA) {
		return length_km * exp(-max(0.0, 0.5 * (low + high)));
	}
	float below_sea = max(-low, 0.0);
	float layer = exp(-max(low, 0.0)) - exp(-high);
	return length_km * (below_sea + layer) / delta;
}

float maritime_coastal_length(float length_km, vec2 heights_km) {
	return maritime_exponential_length(length_km, heights_km, MARITIME_COAST_SCALE_KM);
}

float maritime_spray_load(float extinction_per_km) {
	return smoothstep(MARITIME_SPRAY_EXTINCTION_RANGE.x, MARITIME_SPRAY_EXTINCTION_RANGE.y, extinction_per_km);
}

// Integrates broad coastal haze plus the wave-hugging marine spray sub-layer (x: total depth, y: spray depth).
vec2 maritime_ambient_optical_depth(vec3 eye_km, vec3 ray, vec2 span_km, float extinction, float profile_extinction,
		float sea_level_km) {
	if (extinction <= 0.0 || span_km.y <= span_km.x) { return vec2(0.0); }
	float length_km = span_km.y - span_km.x;
	vec2 heights_km = eye_km.y - sea_level_km + ray.y * span_km;
	float coastal_length_km = maritime_coastal_length(length_km, heights_km);
	float depth = extinction * mix(coastal_length_km, length_km, MARITIME_BROAD_DENSITY);
	float spray_load = maritime_spray_load(profile_extinction);
	if (spray_load <= 0.0) { return vec2(depth, 0.0); }
	float spray_length_km = maritime_exponential_length(length_km, heights_km, MARITIME_SPRAY_SCALE_KM);
	float spray_depth = spray_load * MARITIME_SPRAY_EXTINCTION_PER_KM * spray_length_km;
	return vec2(depth + spray_depth, spray_depth);
}

vec2 maritime_clip_slab(vec2 span_km, float offset_km, float slope, vec2 slab_km) {
	if (abs(slope) < MARITIME_PARALLEL_SLOPE) {
		return offset_km >= slab_km.x && offset_km <= slab_km.y ? span_km : vec2(0.0);
	}
	vec2 bounds_km = (slab_km - offset_km) / slope;
	return vec2(max(span_km.x, min(bounds_km.x, bounds_km.y)), min(span_km.y, max(bounds_km.x, bounds_km.y)));
}

vec2 maritime_clip_front_band(vec2 span, vec2 eye, vec2 slope, vec2 depth, float top) {
	vec2 wet = maritime_clip_slab(span, eye.x, slope.x, depth);
	if (wet.y <= wet.x) { return wet; }
	return maritime_clip_slab(wet, eye.y, slope.y, vec2(0.0, top));
}

float maritime_front_band_length(vec2 wet, vec2 eye, vec2 slope, vec2 depth, float top) {
	float length_km = wet.y - wet.x;
	if (length_km <= 0.0) { return 0.0; }
	// Two Gauss points integrate the quadratic front profile times the linear altitude fade exactly.
	vec2 distances_km = wet.x + length_km * MARITIME_GAUSS_POINTS;
	vec2 across = (eye.x + slope.x * distances_km - depth.x) / (depth.y - depth.x);
	vec2 height_weight = 1.0 - (eye.y + slope.y * distances_km) / top;
	vec2 density = clamp(4.0 * across * (1.0 - across) * height_weight, vec2(0.0), vec2(1.0));
	return 0.5 * length_km * (density.x + density.y);
}

float maritime_wall_optical_depth(vec3 eye_km, vec3 ray, vec2 span_km, float sea_level_km, vec4 front) {
	if (front.w <= 0.0 || span_km.y <= span_km.x) { return 0.0; }
	vec2 eye = vec2(front.z - dot(front.xy, eye_km.xz), eye_km.y - sea_level_km);
	vec2 slope = vec2(-dot(front.xy, ray.xz), ray.y);
	vec2 veil_span = maritime_clip_front_band(span_km, eye, slope, MARITIME_FRONT_VEIL_KM, MARITIME_FRONT_VEIL_TOP_KM);
	// The low mist lies entirely inside the broad veil.
	if (veil_span.y <= veil_span.x) { return 0.0; }
	float veil = maritime_front_band_length(veil_span, eye, slope, MARITIME_FRONT_VEIL_KM, MARITIME_FRONT_VEIL_TOP_KM);
	vec2 mist_span = maritime_clip_front_band(span_km, eye, slope, MARITIME_WALL_DEPTH_KM, MARITIME_WALL_TOP_KM);
	float low_mist = maritime_front_band_length(mist_span, eye, slope, MARITIME_WALL_DEPTH_KM, MARITIME_WALL_TOP_KM);
	return front.w * (MARITIME_FRONT_VEIL_EXTINCTION_PER_KM * veil + MARITIME_WALL_EXTINCTION_PER_KM * low_mist);
}

vec3 maritime_wall_airlight(vec3 open_airlight) {
	return MARITIME_WALL_AIR_TINT * open_airlight;
}

vec3 maritime_visibility_airlight(vec4 profile, vec3 ray, vec3 sun, bool physical) {
	if (physical || sun.y <= MARITIME_AIRLIGHT_DIRECT_TWILIGHT.x) { return profile.rgb; }
	float daylight = smoothstep(MARITIME_AIRLIGHT_DIRECT_TWILIGHT.x, MARITIME_AIRLIGHT_DIRECT_TWILIGHT.y, sun.y);
	float high_sun = smoothstep(MARITIME_AIRLIGHT_LOW_SUN.x, MARITIME_AIRLIGHT_LOW_SUN.y, sun.y);
	float wet = smoothstep(MARITIME_AIRLIGHT_WET_EXTINCTION.x, MARITIME_AIRLIGHT_WET_EXTINCTION.y, profile.w);
	float strength = daylight * mix(1.0, 0.30, high_sun) * mix(1.0, 0.43, wet);
	float facing = dot(ray, sun);
	float forward = max(facing, 0.0);
	vec3 offset = MARITIME_SUNWARD_COLOR_OFFSET * (forward * forward)
			+ MARITIME_ANTISOLAR_COLOR_OFFSET * max(-facing, 0.0);
	return profile.rgb * (vec3(1.0) + strength * offset);
}

vec4 maritime_visibility_segment(vec3 eye_km, vec3 ray, vec2 span_km, vec4 profile, float sea_level_km, vec4 front,
		vec3 sun, bool physical, float optical_depth_scale) {
	if (profile.w <= 0.0 || span_km.y <= span_km.x) { return vec4(0.0, 0.0, 0.0, 1.0); }
	float fair_extinction = physical ? MARITIME_LOG_TEN / MARITIME_PHYSICAL_BASE_VISIBILITY_KM : 0.0;
	float extinction = max(0.0, profile.w - fair_extinction);
	vec2 ambient = maritime_ambient_optical_depth(eye_km, ray, span_km, extinction, profile.w, sea_level_km);
	float wall_depth = maritime_wall_optical_depth(eye_km, ray, span_km, sea_level_km, front);
	float optical_depth = ambient.x + wall_depth;
	float transmittance = exp(-optical_depth * optical_depth_scale);
	vec3 tint = maritime_visibility_airlight(profile, ray, sun, physical);
	float safe_depth = max(optical_depth, MARITIME_MIN_OPTICAL_DEPTH);
	if (ambient.y > 0.0) {
		tint = mix(tint, tint * MARITIME_SPRAY_AIRLIGHT_BOOST, ambient.y / safe_depth);
	}
	if (wall_depth > 0.0) {
		tint = mix(tint, maritime_wall_airlight(profile.rgb), wall_depth / safe_depth);
	}
	return vec4(tint * (1.0 - transmittance), transmittance);
}

#endif
