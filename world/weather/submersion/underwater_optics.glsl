#[versions]
single = "";
msaa = "#define MULTISAMPLED";

#[compute]
#version 450
VERSION_DEFINES
#ifdef MULTISAMPLED
#extension GL_EXT_samplerless_texture_functions : require
#endif

layout(local_size_x = 8, local_size_y = 8) in;
layout(rgba16f, set = 0, binding = 0) uniform image2D scene_color;
#ifdef MULTISAMPLED
layout(set = 0, binding = 1) uniform texture2DMS scene_depth;
layout(set = 0, binding = 3) uniform texture2DMS scene_samples;
#else
layout(set = 0, binding = 1) uniform sampler2D scene_depth;
#endif
layout(std140, set = 0, binding = 2) uniform Optics {
	mat4 view_from_clip;
	vec4 up_and_downwelling;
	vec4 extinction_and_eye_depth;
	vec4 scatter_and_far;
	vec4 sun_and_energy;
	vec4 east_and_eye_x;
	vec4 north_and_eye_z;
	vec4 wave_time;
} water;

const vec3 DOWNWELLING_PER_M = vec3(0.44, 0.25, 0.18);
const vec2 NEAR_SCATTER_M = vec2(0.10, 1.20);
const float ANISOTROPY = 0.52;
const float HORIZON_FADE_START = 0.68;

float forward_scatter(float cosine) {
	float g = ANISOTROPY;
	float peak_normalized = (1.0 - g) * inversesqrt(1.0 + g * g - 2.0 * g * clamp(cosine, -1.0, 1.0));
	return peak_normalized * peak_normalized * peak_normalized;
}

vec3 integrate_scatter(vec3 start_light, vec3 end_light, vec3 effective, float path_m) {
	// Integrate from the attenuated endpoints so rising rays stay stable even when effective extinction is negative.
	vec3 scaled = effective * path_m;
	bvec3 near_zero = lessThan(abs(scaled), vec3(0.05));
	vec3 exact = (start_light - end_light) / mix(effective, vec3(1.0), near_zero);
	return mix(exact, 0.5 * (start_light + end_light) * path_m, near_zero);
}

vec2 horizontal_coordinates(vec3 point) {
	return vec2(dot(point, water.east_and_eye_x.xyz), dot(point, water.north_and_eye_z.xyz));
}

float average_wave(float phase, float half_span) {
	float sinc = abs(half_span) < 0.002 ? 1.0 : sin(half_span) / half_span;
	return cos(phase + half_span) * sinc;
}

float sun_rays(vec3 start, vec3 ray, float vertical, float eye_depth, float path_m, float overhead) {
	if (water.sun_and_energy.w <= 0.0 || path_m <= 0.0) return 0.0;
	vec3 sun = water.sun_and_energy.xyz;
	vec3 surface_projection = sun / dot(sun, water.up_and_downwelling.xyz);
	vec2 entry = horizontal_coordinates(start + surface_projection * eye_depth)
		+ vec2(water.east_and_eye_x.w, water.north_and_eye_z.w);
	vec2 half_span = horizontal_coordinates(ray - surface_projection * vertical) * (0.5 * path_m);
	const vec2 PRIMARY_WAVE = vec2(1.65, 0.56);
	const vec2 CROSS_WAVE = vec2(-0.92, 1.55);
	float time = water.wave_time.x;
	// A wave band that crosses the ray many times averages out instead of forming a distant stripe.
	float band = average_wave(dot(entry, PRIMARY_WAVE) - time * 0.64, dot(half_span, PRIMARY_WAVE));
	float cross_wave = average_wave(dot(entry, CROSS_WAVE) + time * 0.46, dot(half_span, CROSS_WAVE));
	float focus = smoothstep(0.11, 0.82, 0.78 * band + 0.22 * cross_wave);
	float depth = max(0.0, eye_depth - 0.5 * path_m * vertical);
	return water.sun_and_energy.w * (0.74 * forward_scatter(dot(ray, sun))
		+ focus * (0.26 + 2.16 * overhead) * exp(-0.12 * depth));
}

vec3 water_radiance(vec3 scene, vec3 start, vec3 ray, float vertical, float eye_depth, float path_m) {
	vec3 extinction = water.extinction_and_eye_depth.rgb;
	vec3 downwelling = DOWNWELLING_PER_M * water.up_and_downwelling.w;
	float end_depth = max(0.0, eye_depth - path_m * vertical);
	vec3 start_light = exp(-downwelling * eye_depth);
	vec3 end_light = exp(-(extinction * path_m + downwelling * end_depth));
	vec3 integral = integrate_scatter(start_light, end_light, extinction - downwelling * vertical, path_m);
	float overhead = smoothstep(-0.20, 0.75, vertical);
	float sky_phase = 0.28 + 1.95 * forward_scatter(vertical) + 0.85 * overhead;
	float direct = sun_rays(start, ray, vertical, eye_depth, path_m, overhead);
	float near_weight = smoothstep(NEAR_SCATTER_M.x, NEAR_SCATTER_M.y, path_m);
	vec3 scatter = water.scatter_and_far.rgb * extinction * integral;
	return scene * end_light + scatter * near_weight * (vec3(sky_phase) + direct * vec3(0.48, 1.22, 1.0));
}

vec4 apply_optics(vec4 scene, vec2 ndc, float depth) {
	vec4 hit = water.view_from_clip * vec4(ndc, depth, 1.0);
	vec3 point = hit.xyz / hit.w;
	vec3 up = water.up_and_downwelling.xyz;
	bool orthographic = water.view_from_clip[2][3] == 0.0;
	float distance_m = orthographic ? -point.z : length(point);
	vec3 ray = orthographic ? vec3(0.0, 0.0, -1.0) : point / distance_m;
	vec3 start = orthographic ? vec3(point.xy, 0.0) : vec3(0.0);
	float signed_eye_depth = water.extinction_and_eye_depth.w - dot(up, start);
	float eye_depth = max(0.0, signed_eye_depth);
	float vertical = clamp(dot(up, ray), -1.0, 1.0);
	float limit_m = water.scatter_and_far.w;
	float path_m = depth == 0.0 ? limit_m : min(distance_m, limit_m);
	// For wet split-view pixels whose eye is in air, start the integral at the entry into the water.
	if (signed_eye_depth < 0.0 && vertical < 0.0) {
		float entry_m = min(path_m, signed_eye_depth / vertical);
		start += ray * entry_m;
		path_m -= entry_m;
	}
	if (vertical > 0.0) path_m = min(path_m, eye_depth / vertical);
	float contrast = depth == 0.0 ? 0.0 : 1.0 - smoothstep(HORIZON_FADE_START * limit_m, limit_m, distance_m);
	return vec4(water_radiance(scene.rgb * contrast, start, ray, vertical, eye_depth, path_m), scene.a);
}

void main() {
	ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(scene_color);
	if (any(greaterThanEqual(pixel, size))) return;
	vec2 ndc = (vec2(pixel) + 0.5) * (2.0 / vec2(size)) - 1.0;
	float depth = texelFetch(scene_depth, pixel, 0).r;
#ifdef MULTISAMPLED
	int count = textureSamples(scene_depth);
	bool same_depth = true;
	for (int i = 1; i < count; i++) {
		same_depth = same_depth && depth == texelFetch(scene_depth, pixel, i).r;
	}
	// With one optical path, attenuation is linear in the resolved scene color.
	if (!same_depth) {
		vec4 result = vec4(0.0);
		for (int i = 0; i < count; i++) {
			result += apply_optics(texelFetch(scene_samples, pixel, i), ndc, texelFetch(scene_depth, pixel, i).r);
		}
		imageStore(scene_color, pixel, result / float(count));
		return;
	}
#endif
	imageStore(scene_color, pixel, apply_optics(imageLoad(scene_color, pixel), ndc, depth));
}
