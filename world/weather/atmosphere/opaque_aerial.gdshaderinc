layout(std140, set=0, binding=0) uniform AtmosphereCamera {
	mat4 view_from_clip;
	mat4 world_from_view;
	vec4 solar_and_ortho;
	vec4 native_fog;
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
	return max(0.0, dot(white - black, ATM_LUMINANCE)) / native_fog.y;
}

void main() {
	float depth = sample_depth(ivec2(gl_FragCoord.xy));
	if (depth <= 0.0) { discard; }
	vec2 uv = gl_FragCoord.xy / vec2(depth_size());
	vec4 view = view_from_clip * vec4(uv * 2.0 - 1.0, depth, 1.0);
	vec3 point = view.xyz / view.w;
	float view_depth = -point.z;
	float fog_reach = native_fog.x;
	if (view_depth <= max(fog_reach, ATM_MIN_VIEW_DEPTH_M)) { discard; }
	bool ortho = solar_and_ortho.w > 0.5;
	vec3 view_ray = ortho ? vec3(0.0, 0.0, -1.0) : normalize(point);
	vec3 ray = normalize(mat3(world_from_view) * view_ray);
	float distance_km = (ortho ? view_depth : length(point)) * ATM_WORLD_TO_KM;
	float native_end_km = fog_reach * (distance_km / view_depth);
	vec4 air = atmospheric_tail(ray, distance_km, native_end_km);
	float opacity = 1.0 - air.a;
	vec3 local_scatter = textureLod(fog_over_black, uv, 0.0).rgb;
	frag_color = vec4(local_scatter * opacity + exposed_native_transmittance(uv) * air.rgb * native_fog.z, opacity);
}
