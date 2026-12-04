shader_type canvas_item;
render_mode unshaded, blend_mix;
#include "liquid_wavefront.gdshaderinc"

uniform sampler2D ink_atlas : filter_linear, repeat_enable;
uniform vec4 u_dynamics = vec4(0.0); // Velocity, radial phase, wet radius, wet opacity
uniform vec2 u_wind_dir = vec2(0.0);
uniform vec4 u_weather = vec4(0.0); // Integrated wind XY, impact pulse, guarded padding
uniform vec4 sea_ink : source_color = vec4(0.043137, 0.074510, 0.094118, 1.0);
uniform vec4 pooled_ink : source_color = vec4(0.015686, 0.031373, 0.047059, 1.0);
uniform vec4 sea_mist : source_color = vec4(0.168627, 0.243137, 0.290196, 1.0);
uniform float u_ink_opacity = 1.0;

const int ATLAS_SIZE = 512;

vec2 complex_product(vec2 a, vec2 b) {
	return vec2(a.x * b.x - a.y * b.y, a.x * b.y + a.y * b.x);
}

float viscous_fingers(vec2 direction, float cloud) {
	vec2 square = complex_product(direction, direction);
	vec2 fourth = complex_product(square, square);
	vec2 fifth = complex_product(fourth, direction);
	vec2 seventh = complex_product(fifth, square);
	return 0.55 * fifth.y + 0.28 * seventh.x + (cloud - 0.5) * 0.75;
}

float splash(vec2 radial, vec2 direction, float front, float fibre, float speed) {
	float sector = (atan(direction.y, direction.x + 0.000001) / TAU + 0.61) * 5.0;
	float cell = floor(sector + 0.5);
	float arc = (sector - cell) * TAU / 5.0;
	float seed = fract(mod(cell, 5.0) * 0.618034 + 0.26);
	float lead = mix(0.022, 0.070, seed) * (0.54 + 0.46 * u_weather.z);
	vec2 point = vec2(front - lead, arc * length(radial));
	float drop = length(point * vec2(1.0, 1.45)) - mix(0.004, 0.010, seed);
	float edge = max(fwidth(drop) * 0.72, 0.001);
	float breaking = smoothstep(0.50, 0.80, speed) * step(0.0, u_dynamics.x);
	float burst = smoothstep(0.15, 0.34, u_weather.z) * smoothstep(0.554, 0.64, u_active_radius);
	return (1.0 - smoothstep(-edge, edge, drop)) * breaking * burst * smoothstep(0.18, 0.53, fibre);
}

void fragment() {
	float p = u_active_radius;
	float wet_radius = max(p, u_dynamics.z);
	float main_front = liquid_front(liquid_point, p);
	float wet_front = wet_radius > p ? liquid_front(liquid_point, wet_radius) : main_front;
	// Keep all derivatives inside the optical region and skip atlas reads in empty padding.
	if (min(main_front, wet_front) > 0.20) {
		discard;
	}
	float speed_mag = clamp(abs(u_dynamics.x) * 0.45, 0.0, 1.0) * (1.0 - reduce_motion);
	vec2 radial = liquid_point - drop_center(p, drop_morph(p));
	vec2 r_dir = radial * inversesqrt(max(dot(radial, radial), 0.00000001));
	vec2 advect = liquid_point - ink_origin();
	vec2 advection_dir = advect * inversesqrt(max(dot(advect, advect), 0.00000001));
	vec2 drift = u_weather.xy + advection_dir * (u_dynamics.y * 0.24);
	vec2 drift_uv = liquid_point * 0.72 - drift;
	float swell = texture(ink_atlas, drift_uv).r;
	vec2 wind_shear = u_wind_dir * dot(liquid_point, vec2(0.021, 0.036));
	vec2 eddy_uv = liquid_point * 1.32 - drift * 1.82 + vec2(0.31, 0.57) + wind_shear;
	vec2 eddy = texture(ink_atlas, eddy_uv + vec2(swell * 0.12, -swell * 0.08)).rg;
	ivec2 pixel = ivec2(FRAGCOORD.xy) % ivec2(ATLAS_SIZE);
	vec3 grain = texelFetch(ink_atlas, pixel, 0).gba;
	float cloud = mix(swell, eddy.x, 0.40);

	float motion_edge = smoothstep(0.554, 0.64, p) * (1.0 - reduce_motion);
	float fingers = viscous_fingers(r_dir, cloud) * mix(0.012, 0.068, speed_mag) * motion_edge;
	float stipple = (eddy.y - 0.45) * mix(0.011, 0.033, speed_mag);
	float signed_front = main_front - fingers - stipple * (motion_edge + 0.65 * reduce_motion);
	float feather = max(0.75 * fwidth(signed_front), mix(0.011, 0.0015, speed_mag));
	float arrival = smoothstep(0.0, 0.048, p);
	float ink_mask = (1.0 - smoothstep(-feather, feather, signed_front)) * arrival;
	float droplets = 0.0;
	if (u_dynamics.x > 0.0 && speed_mag > 0.50 && p > 0.554) {
		droplets = splash(radial, r_dir, signed_front, eddy.y, speed_mag);
	}

	wet_front -= fingers * 0.45;
	float wet_fibres = wet_front + (grain.x - 0.46) * 0.023;
	float wet = (1.0 - smoothstep(0.005, 0.053, wet_fibres)) * (0.12 + 0.11 * cloud);
	float fading_wet = mix(smoothstep(0.12, 0.74, grain.x), 1.0, u_dynamics.w);
	wet *= smoothstep(0.0, 0.06, wet_radius) * u_dynamics.w * fading_wet;
	float halo = 1.0 - smoothstep(feather, feather + 0.027, signed_front);
	wet = max(wet, halo * arrival * (0.14 + 0.08 * speed_mag));

	float pooling = 1.0 - smoothstep(0.001, 0.042, abs(signed_front + 0.013));
	vec2 grad = vec2(dFdx(ink_mask), dFdy(ink_mask));
	float sheen = max(0.0, dot(grad, vec2(0.40, 0.92))) * speed_mag;
	float grain_tint = (grain.y - 0.5) * 0.16 + (grain.x - 0.5) * 0.025;
	float lift = smoothstep(0.22, 0.82, cloud) * 0.34 + grain_tint;
	vec3 body = mix(sea_ink.rgb, sea_mist.rgb, max(0.0, lift));
	body = mix(body, pooled_ink.rgb, pooling * 0.85) + sea_mist.rgb * min(0.5, sheen);
	float core_alpha = max(ink_mask * (0.96 + 0.03 * cloud), droplets * 0.86);
	float alpha = core_alpha + wet * (1.0 - core_alpha);
	vec3 pigment = mix(sea_mist.rgb, body, core_alpha / max(alpha, 0.0001));
	pigment = max(vec3(0.0), pigment + vec3((grain.z - 0.5) * 0.00078));
	vec2 guard = min(UV, 1.0 - UV) / max(fwidth(UV), vec2(0.00001));
	float edge_guard = smoothstep(2.0, u_weather.w, min(guard.x, guard.y));
	COLOR = vec4(paper_light(pigment), min(1.0, alpha * u_ink_opacity) * edge_guard);
}
