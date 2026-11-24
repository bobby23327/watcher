#include "res://world/weather/swell_dynamics.gdshaderinc"
#include "res://world/weather/wave_particles.gdshaderinc"
#include "res://world/weather/fft_sampling.gdshaderinc"

uniform vec2 ocean_wind = vec2(0.8105, -0.5858);
uniform float wave_clock = 0.0;
uniform float wave_scale = 1.0;
uniform float orbital_steepness : hint_range(0.0, 1.0) = 0.8;
uniform float squall : hint_range(0.0, 1.0) = 0.0;
uniform float shoreline_extent : hint_range(0.3, 2.0) = 1.0;
uniform sampler2D crest_front_field : hint_default_black, repeat_disable, filter_linear;
uniform vec4 crest_front_domain = vec4(0.0);
uniform float offshore_rise_m = 0.0;

float offshore_height(vec2 world_xz) {
	vec2 domain = vec2(textureSize(coastal_bed, 0)) * BED_CELL_M;
	return offshore_rise_m * textureLod(coastal_bed, world_xz / domain + 0.5, 0.0).b;
}

vec3 offshore_surface(vec2 world_xz) {
	float height = offshore_height(world_xz);
	if (height == 0.0 || height == offshore_rise_m) return vec3(height, 0.0, 0.0);
	vec2 step_x = vec2(BED_CELL_M, 0.0);
	vec2 slope = vec2(offshore_height(world_xz + step_x) - offshore_height(world_xz - step_x),
			offshore_height(world_xz + step_x.yx) - offshore_height(world_xz - step_x.yx));
	return vec3(height, slope / (2.0 * BED_CELL_M));
}

const vec2 WHITECAP_HEIGHT_RANGE_M = vec2(0.36, 0.78);
const float SHOAL_BREAK_HEIGHT_RELIEF_M = 0.12;
const vec2 WHITECAP_COMPRESSION = vec2(0.073, 0.148);
const float SHOAL_BREAK_COMPRESSION_RELIEF = 0.032;
const float BREAKING_COMPRESSION_RAMP = 0.084;
const vec2 TRAILING_SLOPE_RANGE = vec2(0.11, 0.40);
const vec2 SPILLING_FACE_SLOPE = vec2(0.35, 0.73);

void sample_swell_orbits_at(vec2 source, float span, float clock,
		out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	sample_fft_orbits(source, span, clock, orbital_steepness, displacement, gradient, mapping);
}

vec2 ocean_parcel_step(mat2 mapping, vec2 residual) {
	const float MIN_RESOLVABLE_JACOBIAN = 0.18;
	if (determinant(mapping) < MIN_RESOLVABLE_JACOBIAN) {
		return residual * 0.65;
	}
	vec2 correction = inverse(mapping) * residual;
	return correction * min(1.0, 6.0 / max(length(correction), 0.001));
}

vec2 ocean_world_gradient(mat2 mapping, vec2 gradient) {
	float area = determinant(mapping);
	float denominator = max(abs(area), 0.10) * (area < 0.0 ? -1.0 : 1.0);
	return vec2(mapping[1].y * gradient.x - mapping[0].y * gradient.y,
			-mapping[1].x * gradient.x + mapping[0].x * gradient.y) / denominator;
}

void apply_local_surface(vec2 source, float span, float clock, mat2 mapping, inout vec3 displacement, inout vec2 gradient) {
	vec3 local_wave = particle_wave_surface(source + displacement.xz, clock);
	displacement.y += local_wave.x;
	gradient += transpose(mapping) * local_wave.yz;
}

void sample_swell_surface_at(vec2 source, float span, float clock, out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	sample_swell_orbits_at(source, span, clock, displacement, gradient, mapping);
	apply_local_surface(source, span, clock, mapping, displacement, gradient);
}

void sample_swell_surface(vec2 source, float span, out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	sample_swell_surface_at(source, span, wave_clock, displacement, gradient, mapping);
}

float shoal_breaking_weight(float elevation, vec2 slope, float depth_m) {
	const vec2 BREAKER_HEIGHT_DEPTH_RATIO = vec2(0.56, 0.94);
	const vec2 SWASH_FACE_SLOPE = vec2(0.09, 0.34);
	float wet = smoothstep(0.04, 0.45, depth_m + elevation);
	float crest_to_depth = 2.0 * max(elevation, 0.0) / max(depth_m, 0.28);
	float overshoot = smoothstep(BREAKER_HEIGHT_DEPTH_RATIO.x, BREAKER_HEIGHT_DEPTH_RATIO.y, crest_to_depth);
	return wet * overshoot * smoothstep(SWASH_FACE_SLOPE.x, SWASH_FACE_SLOPE.y, length(slope));
}

float swell_breaking_weight(float height_m, float compression, vec2 world_gradient, float depth_m) {
	float shoal = seabed_shoaling_weight(depth_m / shoreline_extent);
	float relative_height = height_m / max(wave_scale, 0.001);
	vec2 heights = WHITECAP_HEIGHT_RANGE_M - shoal * SHOAL_BREAK_HEIGHT_RELIEF_M;
	float high_water = smoothstep(heights.x, heights.y, relative_height);
	float threshold = mix(WHITECAP_COMPRESSION.x, WHITECAP_COMPRESSION.y, squall) - shoal * SHOAL_BREAK_COMPRESSION_RELIEF;
	float folding = smoothstep(threshold, threshold + BREAKING_COMPRESSION_RAMP, compression);
	// Water spills toward the direction of travel. Steep backs of crossing waves stay dark.
	float face_slope = -dot(world_gradient, normalize(ocean_wind));
	float back_slope = -face_slope / max(wave_scale, 0.001);
	float spilling = 1.0 - smoothstep(TRAILING_SLOPE_RANGE.x, TRAILING_SLOPE_RANGE.y, back_slope);
	float wind_break = smoothstep(SPILLING_FACE_SLOPE.x, SPILLING_FACE_SLOPE.y, face_slope) * squall * smoothstep(0.025, threshold, compression);
	return max(high_water * max(folding * spilling, wind_break), shoal * shoal_breaking_weight(height_m, world_gradient, depth_m));
}

float crest_front_breaking(vec2 source, float instability) {
	vec2 centered = (source - crest_front_domain.xy) * crest_front_domain.z;
	float edge = max(abs(centered.x), abs(centered.y));
	float surveyed = crest_front_domain.w * (1.0 - smoothstep(0.35, 0.49, edge));
	if (surveyed <= 0.0 || instability <= 0.0) return instability;
	float front = textureLod(crest_front_field, centered + 0.5, 0.0).r;
	// Isolated spill still occurs on unsurveyed weak tips. Active fronts can meet on a common ridge.
	float spreading = clamp(instability * 0.59 + front * sqrt(instability) * 0.92, 0.0, 1.0);
	return mix(instability, spreading, surveyed);
}
