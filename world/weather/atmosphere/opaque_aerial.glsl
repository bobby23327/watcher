#[versions]
plain = "";
msaa = "#define ATM_OPAQUE_MSAA";

#[vertex]
#version 450
#include "res://world/weather/cloud_rendering/cloud_resolve_vertex.gdshaderinc"

#[fragment]
#version 450
VERSION_DEFINES

layout(std140, set=0, binding=0) uniform AtmosphereCamera {
	mat4 view_from_clip;
	mat4 world_from_view;
	vec4 solar_and_ortho;
	float native_fog_length_m;
	float background_energy;
	float skylight;
	bool physical;
	vec4 eye_and_sea_level_km;
	vec4 visibility_profile;
	vec4 cloud_wall_front;
};

#ifdef ATM_OPAQUE_MSAA
layout(set=0, binding=1) uniform sampler2DMS opaque_depth;
#else
layout(set=0, binding=1) uniform sampler2D opaque_depth;
#endif
layout(set=0, binding=2) uniform sampler2D fog_over_black;
layout(set=0, binding=3) uniform sampler2D fog_over_white;
layout(set=0, binding=4) uniform sampler2D atmosphere_aerial;

#define solar_direction solar_and_ortho.xyz
#include "res://world/weather/atmosphere/optics.gdshaderinc"
#include "res://world/weather/atmosphere/aerial_sampling.gdshaderinc"
#include "res://world/weather/atmosphere/maritime_visibility_math.gdshaderinc"

layout(location=0) out vec4 frag_color;

const float ATM_WORLD_TO_KM = 0.001;
const vec3 ATM_LUMINANCE = vec3(0.2126, 0.7152, 0.0722);
const float ATM_MIN_TRANSMISSION = 0.0001;
const float ATM_MIN_VIEW_DEPTH_M = 0.01;

ivec2 depth_size() {
#ifdef ATM_OPAQUE_MSAA
	return textureSize(opaque_depth);
#else
	return textureSize(opaque_depth, 0);
#endif
}

float sample_depth(ivec2 pixel) {
#ifdef ATM_OPAQUE_MSAA
	return texelFetch(opaque_depth, pixel, gl_SampleID).r;
#else
	return texelFetch(opaque_depth, pixel, 0).r;
#endif
}

vec4 atmospheric_tail(vec3 ray, float far_km, float near_km) {
	vec2 angles = atmosphere_angles(ray);
	vec4 front = sample_aerial(angles, near_km);
	vec4 total = sample_aerial(angles, far_km);
	float inverse_front = 1.0 / max(front.a, ATM_MIN_TRANSMISSION);
	return vec4(max(total.rgb - front.rgb, vec3(0.0)) * inverse_front, clamp(total.a * inverse_front, 0.0, 1.0));
}

vec4 far_air(vec3 eye_km, vec3 ray, vec2 span_km) {
	vec4 weather = maritime_visibility_segment(eye_km, ray, span_km, visibility_profile,
		eye_and_sea_level_km.w, cloud_wall_front, solar_direction, physical, 1.0);
	if (!physical) { return weather; }
	vec4 clear_air = atmospheric_tail(ray, span_km.y, span_km.x);
	return vec4(weather.rgb + weather.a * clear_air.rgb * skylight, weather.a * clear_air.a);
}

float exposed_native_transmittance(vec2 uv) {
	// Compare the probes at the common quarter-resolution footprint.
	vec2 dimensions = vec2(textureSize(fog_over_white, 0));
	vec2 base = floor(uv * dimensions - 0.5);
	vec2 centre = (base + 0.5) / dimensions;
	vec2 step_uv = 1.0 / dimensions;
	vec3 low_black = textureLod(fog_over_black, centre, 0.0).rgb;
	vec3 black_x = textureLod(fog_over_black, centre + vec2(step_uv.x, 0.0), 0.0).rgb;
	vec3 black_y = textureLod(fog_over_black, centre + vec2(0.0, step_uv.y), 0.0).rgb;
	vec3 black_xy = textureLod(fog_over_black, centre + step_uv, 0.0).rgb;
	vec2 blend = fract(uv * dimensions - 0.5);
	vec3 black = mix(mix(low_black, black_x, blend.x), mix(black_y, black_xy, blend.x), blend.y);
	vec3 white = textureLod(fog_over_white, uv, 0.0).rgb;
	return max(0.0, dot(white - black, ATM_LUMINANCE)) / background_energy;
}

void main() {
	float depth = sample_depth(ivec2(gl_FragCoord.xy));
	if (depth <= 0.0) { discard; }
	vec2 uv = gl_FragCoord.xy / vec2(depth_size());
	vec4 view = view_from_clip * vec4(uv * 2.0 - 1.0, depth, 1.0);
	float view_depth_m = -(view.z / view.w);
	if (view_depth_m <= max(native_fog_length_m, ATM_MIN_VIEW_DEPTH_M)) { discard; }
	vec3 point = vec3(view.xy / view.w, -view_depth_m);
	bool ortho = solar_and_ortho.w > 0.5;
	vec3 view_ray = ortho ? vec3(0.0, 0.0, -1.0) : normalize(point);
	vec3 ray = normalize(mat3(world_from_view) * view_ray);
	vec3 eye_km = eye_and_sea_level_km.xyz;
	if (ortho) { eye_km += mat3(world_from_view) * vec3(point.xy * ATM_WORLD_TO_KM, 0.0); }
	float distance_km = (ortho ? view_depth_m : length(point)) * ATM_WORLD_TO_KM;
	float native_end_km = native_fog_length_m * (distance_km / view_depth_m);
	vec4 air = far_air(eye_km, ray, vec2(native_end_km, distance_km));
	float opacity = 1.0 - air.a;
	vec3 local_scatter = textureLod(fog_over_black, uv, 0.0).rgb;
	// Restore only the foreground radiance covered by the far-air blend.
	frag_color = vec4(local_scatter * opacity + exposed_native_transmittance(uv) * air.rgb, opacity);
}
