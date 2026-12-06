#include "res://world/weather/mesh_fft_sampling.gdshaderinc"
#include "res://world/weather/hills/ocean_hill_coupling.gdshaderinc"
#include "res://world/weather/sea_surface_modulation.gdshaderinc"
#include "res://world/weather/swell_orbit_limit.gdshaderinc"
#include "res://world/voyage/obstacles/surface/voyage_obstacle_water.gdshaderinc"
#include "res://world/weather/whirlpool/whirlpool_surface.gdshaderinc"
#include "res://world/weather/rogue_wave/rogue_wave_surface.gdshaderinc"
#include "res://world/weather/ring_wave/ring_wave_surface.gdshaderinc"

#include "res://world/weather/coast_frame.gdshaderinc"
#include "res://world/weather/tide_pools.gdshaderinc"
#include "res://world/weather/shore_impact/rock_waterline.gdshaderinc"
#include "res://world/weather/shore_backwash.gdshaderinc"

uniform vec2 ocean_wind = vec2(0.8105, -0.5858);
uniform float wave_clock = 0.0;
uniform float wave_scale = 1.0;
uniform float orbital_steepness : hint_range(0.0, 1.0) = 0.8;
uniform float squall : hint_range(0.0, 1.0) = 0.0;
uniform float shoreline_extent : hint_range(0.3, 2.0) = 1.0;
uniform sampler2D crest_front_field : hint_default_black, repeat_disable, filter_linear;
uniform vec4 crest_front_domain = vec4(0.0);
uniform float offshore_rise_m = 0.0;
uniform sampler2D u_PitWaveSupport : hint_default_black, repeat_disable, filter_linear;

float tide_wave_at_source(vec2 source) {
	if (u_CoastBounds.z <= 0.0) return 1.0;
	vec2 size = vec2(textureSize(u_PitWaveSupport, 0));
	vec2 survey = vec2(textureSize(u_BarrierMap, 0));
	vec2 padding = (size - survey - 1.0) * 0.5;
	vec2 point = (source - u_CoastBounds.xy) * (survey / u_CoastBounds.zw) + padding;
	if (any(lessThan(point, vec2(0.0))) || any(greaterThanEqual(point, size - 1.0))) return 1.0;
	// The sill is premultiplied so interpolation into dry banks never creates a fictitious sea-level sill.
	vec2 support = textureLod(u_PitWaveSupport, (point + 0.5) / size, 0.0).rg;
	if (support.g <= 0.0) return 1.0;
	float clearance = u_WaveEnvelope - support.r / support.g;
	return mix(1.0, smoothstep(0.0, PIT_WAVE_RECOVERY_M, clearance), support.g);
}

float offshore_height(vec2 world_xz) {
	if (offshore_rise_m == 0.0) return 0.0;
	return offshore_rise_m * coastal_bed_sample(world_xz).b;
}

vec3 offshore_surface(vec2 world_xz) {
	float height = offshore_height(world_xz);
	if (height == 0.0 || height == offshore_rise_m) return vec3(height, 0.0, 0.0);
	float cell_m = sounding_spacing_m();
	vec2 step_x = vec2(cell_m, 0.0);
	vec2 slope = vec2(offshore_height(world_xz + step_x) - offshore_height(world_xz - step_x),
			offshore_height(world_xz + step_x.yx) - offshore_height(world_xz - step_x.yx));
	return vec3(height, slope / (2.0 * cell_m));
}

const vec2 COASTAL_WHITECAP_HEIGHT_RANGE_M = vec2(0.36, 0.78);
const float SHOAL_BREAK_HEIGHT_RELIEF_M = 0.12;
const vec2 COASTAL_WHITECAP_COMPRESSION = vec2(0.073, 0.148);
const float SHOAL_BREAK_COMPRESSION_RELIEF = 0.032;
const vec2 OFFSHORE_WHITECAP_DEPTH_M = vec2(3.0, 12.0);
const vec2 OFFSHORE_WHITECAP_HEIGHT_RANGE_M = vec2(0.12, 0.52);
const vec2 OFFSHORE_WHITECAP_COMPRESSION = vec2(0.038, 0.098);
const float BREAKING_COMPRESSION_RAMP = 0.084;
const vec2 TRAILING_SLOPE_RANGE = vec2(0.11, 0.40);
const vec2 SPILLING_FACE_SLOPE = vec2(0.35, 0.73);

float tide_mean_height(vec2 source, vec2 surface_xz) {
	float attenuation = tide_wave_at_source(source);
	return mix(u_WaveEnvelope, u_TideLevel + offshore_height(surface_xz), attenuation);
}

vec3 tide_mean_surface(vec2 surface_xz, float attenuation) {
	vec3 mean = offshore_surface(surface_xz);
	return vec3(mix(u_WaveEnvelope, u_TideLevel + mean.x, attenuation), mean.yz * attenuation);
}

vec3 limit_coupled_orbit(vec2 source, vec3 wave) {
	wave = ocean_hill_orbit(source, wave, 1.0 - voyage_obstacle_at(source).r);
	wave.xz *= ocean_orbit_limit(source, wave.xz).scale;
	return wave;
}

// Height, coast-space gradient, and ambient FFT gain for the two transient breakers.
vec4 sample_breaking_wave_surface(vec2 source, float span) {
	RogueWaveSurface rogue = sample_rogue_wave_surface(source, span);
	vec4 waves = vec4(rogue.height, rogue.gradient, rogue.ambient_gain);
	add_ring_wave_surface(source, span, waves);
	return waves;
}

float sample_hill_fft_input(vec2 source, float span, float clock, float offset_s,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec4 compression, out vec3 short_form,
		out vec4 hill, out HillWaveFrame frame, out vec4 curvature, out VoyageObstacleMotion shelter,
		out WhirlpoolSurface whirlpool, out vec4 breaking_wave) {
	float attenuation = tide_wave_at_source(source);
	whirlpool = sample_whirlpool_surface(source, span);
	breaking_wave = sample_breaking_wave_surface(source, span);
	float env_gain = whirlpool.ambient_gain * breaking_wave.w;
	hill = hill_at_footprint(source, span);
	shelter = voyage_obstacle_motion(source, span, clock);
	vec2 hill_slope = hill.x * shelter.transmission_slope * whirlpool.ambient_gain;
	hill *= shelter.transmission * whirlpool.ambient_gain;
	vec3 coast = hill_wave_control_mask(source);
	frame = hill_wave_frame(hill, coast);
	if (hill_macro_only()) {
		displacement = vec3(0.0, hill.x + attenuation * (whirlpool.height + breaking_wave.x), 0.0);
		gradient = hill.yz + attenuation * (whirlpool.gradient + breaking_wave.yz);
		shelter.lift = vec3(0.0, hill_slope);
		mapping = mat2(1.0);
		compression = vec4(0.0);
		short_form = vec3(0.0);
		curvature = vec4(0.0);
		return attenuation;
	}
	float band_gain = hill_surface_active ? frame.horizontal : 1.0;
	float gain = attenuation * shelter.transmission * env_gain;
	mat3 wind_gains = (sea_surface_mask & SEA_SURFACE_PHYSICAL) != 0
			? sea_surface_wind_gains(sea_surface_waves(source)) : FFT_NOMINAL_WIND_GAINS;
	sample_fft_orbits_with_short_form_at_offset(source, span, offset_s, orbital_steepness, gain * band_gain, hill_fft_frequency(),
			coast, wind_gains, true, displacement, gradient, mapping, compression, short_form, curvature);
	vec2 slope = attenuation * shelter.transmission_slope * env_gain;
	gradient = gain * gradient + displacement.y * slope;
	short_form = gain * short_form + vec3(short_form.z * slope, 0.0);
	curvature *= gain;
	mapping[0] = mix(vec2(1.0, 0.0), mapping[0], gain) + displacement.xz * slope.x;
	mapping[1] = mix(vec2(0.0, 1.0), mapping[1], gain) + displacement.xz * slope.y;
	displacement *= gain;
	shelter.lift = attenuation * shelter.lift + vec3(0.0, hill_slope);
	return attenuation;
}

void add_sea_surface_ring(vec2 source, float span, float attenuation, inout vec3 displacement, inout vec2 gradient) {
	if (hill_macro_only()) return;
	vec3 ring = sea_surface_ring(source, span) * attenuation;
	displacement.y += ring.x;
	gradient += ring.yz;
}

float sample_mesh_hill_orbits(vec2 source, float span, float orbit_pitch, float clock,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec3 short_form,
		out vec4 hill, out vec3 projection, out vec4 curvature, out vec2 raw_orbit, out mat2 unrestricted_mapping,
		out float whirlpool_height) {
	HillWaveFrame frame;
	vec4 compression;
	VoyageObstacleMotion shelter;
	WhirlpoolSurface whirlpool;
	vec4 breaking_wave;
	float attenuation = sample_hill_fft_input(source, span, clock, 0.0, displacement, gradient, mapping, compression, short_form, hill, frame, curvature, shelter, whirlpool, breaking_wave);
	whirlpool_height = attenuation * whirlpool.height;
	projection = vec3(0.0, 0.0, 1.0);
	if (hill_surface_active && !hill_macro_only()) {
		projection.xy = vec2(displacement.y, short_form.z) * frame.amplitude * hill_optical_controls.x;
		projection.z = frame.amplitude * frame.vertical.y;
		couple_hill_tangents(hill, frame, vec3(0.0), vec3(0.0), displacement, gradient, mapping, short_form);
		curvature *= projection.z;
	}
	add_sea_surface_ring(source, span, attenuation, displacement, gradient);
	if (!hill_macro_only()) {
		displacement.y += whirlpool_height + attenuation * breaking_wave.x;
		gradient += attenuation * (whirlpool.gradient + breaking_wave.yz);
	}
	projection.z *= shelter.transmission * whirlpool.ambient_gain * breaking_wave.w;
	displacement.y += shelter.lift.x;
	gradient += shelter.lift.yz;
	raw_orbit = displacement.xz;
	unrestricted_mapping = mapping;
	if (orbit_pitch > 0.0)
		apply_ocean_orbit_limit(ocean_orbit_limit_at_pitch(displacement.xz, vec2(orbit_pitch), vec2(0.0)), displacement, mapping);
	else limit_surface_orbit(source, displacement, mapping);
	return attenuation;
}

float sample_mesh_hill_orbits(vec2 source, float span, float orbit_pitch, float clock,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec3 short_form,
		out vec4 hill, out vec3 projection, out vec4 curvature, out vec2 raw_orbit, out mat2 unrestricted_mapping) {
	float whirlpool_height;
	return sample_mesh_hill_orbits(source, span, orbit_pitch, clock, displacement, gradient, mapping,
			short_form, hill, projection, curvature, raw_orbit, unrestricted_mapping, whirlpool_height);
}

float sample_mesh_hill_orbits(vec2 source, float span, float clock,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec3 short_form, out vec4 hill,
		out vec3 projection, out vec4 curvature, out vec2 raw_orbit, out mat2 unrestricted_mapping) {
	float whirlpool_height;
	return sample_mesh_hill_orbits(source, span, 0.0, clock, displacement, gradient, mapping,
			short_form, hill, projection, curvature, raw_orbit, unrestricted_mapping, whirlpool_height);
}

float sample_unlimited_hill_swell_orbits(vec2 source, float span, float clock, float offset_s,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec4 compression, out vec3 short_form,
		out vec4 hill) {
	HillWaveFrame frame;
	vec4 curvature;
	VoyageObstacleMotion shelter;
	WhirlpoolSurface whirlpool;
	vec4 breaking_wave;
	float attenuation = sample_hill_fft_input(source, span, clock, offset_s, displacement, gradient, mapping, compression, short_form, hill, frame, curvature, shelter, whirlpool, breaking_wave);
	if (hill_surface_active && !hill_macro_only()) couple_hill_surface(source, span, hill, frame, displacement, gradient, mapping, short_form);
	add_sea_surface_ring(source, span, attenuation, displacement, gradient);
	if (!hill_macro_only()) {
		displacement.y += attenuation * (whirlpool.height + breaking_wave.x);
		gradient += attenuation * (whirlpool.gradient + breaking_wave.yz);
	}
	displacement.y += shelter.lift.x;
	gradient += shelter.lift.yz;
	return attenuation;
}

float sample_hill_swell_orbits_at_offset(vec2 source, float span, float clock, float offset_s,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec4 compression, out vec3 short_form,
		out vec4 hill, out mat2 unrestricted_mapping) {
	float attenuation = sample_unlimited_hill_swell_orbits(source, span, clock, offset_s,
			displacement, gradient, mapping, compression, short_form, hill);
	unrestricted_mapping = mapping;
	limit_surface_orbit(source, displacement, mapping);
	return attenuation;
}

float sample_hill_swell_orbits(vec2 source, float span, float clock,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec4 compression, out vec3 short_form,
		out vec4 hill, out mat2 unrestricted_mapping) {
	return sample_hill_swell_orbits_at_offset(source, span, clock, 0.0, displacement, gradient, mapping,
			compression, short_form, hill, unrestricted_mapping);
}

float sample_hill_swell_orbits(vec2 source, float span, float clock,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec4 compression, out vec3 short_form, out vec4 hill) {
	mat2 unrestricted_mapping;
	return sample_hill_swell_orbits(source, span, clock, displacement, gradient, mapping, compression, short_form, hill, unrestricted_mapping);
}

float sample_timed_swell_orbits(vec2 source, float span, float clock, float offset_s,
		out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	vec4 compression;
	vec3 short_form;
	vec4 hill;
	mat2 unrestricted_mapping;
	return sample_hill_swell_orbits_at_offset(source, span, clock, offset_s, displacement, gradient, mapping,
			compression, short_form, hill, unrestricted_mapping);
}

float sample_swell_orbits_at(vec2 source, float span, float clock,
		out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	return sample_timed_swell_orbits(source, span, clock, 0.0, displacement, gradient, mapping);
}

float sample_swell_orbits_at_offset(vec2 source, float span, float offset_s,
		out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	return sample_timed_swell_orbits(source, span, wave_clock + offset_s, offset_s, displacement, gradient, mapping);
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

void apply_backwash_surface(vec2 p, float attenuation, mat2 mapping, inout float elevation, inout vec2 gradient) {
	vec2 held = shore_backwash_sample(shore_backwash, shore_backwash_grid, shore_backwash_blend, p);
	if (held.y <= 0.0) return;
	float mean = mix(u_WaveEnvelope, u_TideLevel + offshore_height(p), attenuation);
	float incident = mean + elevation;
	float lift = backwash_lift(held, incident);
	if (lift <= 0.0) return;
	// Differentiate the lift in shore coordinates before adding it to the parcel-space normal.
	vec2 step_m = 0.5 / (shore_backwash_grid.xy * vec2(textureSize(shore_backwash, 0)));
	vec2 slope = ocean_world_gradient(mapping, gradient);
	vec2 adjacent_y = incident + slope * step_m;
	vec2 lifted = vec2(shore_backwash_height(p + vec2(step_m.x, 0.0), adjacent_y.x),
		shore_backwash_height(p + vec2(0.0, step_m.y), adjacent_y.y));
	gradient += transpose(mapping) * ((lifted - adjacent_y - lift) / step_m);
	elevation += lift;
}

float apply_local_surface_at_offset(vec2 source, float attenuation, float clock, float offset_s,
		mat2 mapping, inout vec3 displacement, inout vec2 gradient) {
	vec2 point = source + displacement.xz;
	vec3 local_wave = hill_macro_only() ? vec3(0.0) : particle_wave_surface_at_offset(point, clock, offset_s) * attenuation;
	if (local_wave != vec3(0.0)) local_wave *= 1.0 - voyage_obstacle_at(point).r;
	displacement.y += local_wave.x;
	gradient += transpose(mapping) * local_wave.yz;
	apply_backwash_surface(point, attenuation, mapping, displacement.y, gradient);
	return local_wave.x;
}

float apply_local_surface(vec2 source, float attenuation, float clock, mat2 mapping, inout vec3 displacement, inout vec2 gradient) {
	return apply_local_surface_at_offset(source, attenuation, clock, 0.0, mapping, displacement, gradient);
}

float plunging_water_fraction() {
	const vec2 SPILL_TO_PLUNGE = vec2(0.16, 0.72);
	return smoothstep(SPILL_TO_PLUNGE.x, SPILL_TO_PLUNGE.y, squall);
}

float spilling_shore_crest(float packet_height_m, float column, float rock) {
	const vec2 SPILL_HEIGHT_M = vec2(0.045, 0.20);
	const vec2 SPILL_HEIGHT_DEPTH_RATIO = vec2(0.065, 0.20);
	const vec2 OUTER_BREAK_DEPTH_M = vec2(1.4, 2.8);
	float shoal = (1.0 - smoothstep(OUTER_BREAK_DEPTH_M.x, OUTER_BREAK_DEPTH_M.y, column))
			* (1.0 - smoothstep(0.20, 0.75, rock)) * smoothstep(0.0, 0.12, column);
	float steep = packet_height_m / max(column - packet_height_m, 0.20);
	return shoal * smoothstep(SPILL_HEIGHT_M.x, SPILL_HEIGHT_M.y, packet_height_m)
			* smoothstep(SPILL_HEIGHT_DEPTH_RATIO.x, SPILL_HEIGHT_DEPTH_RATIO.y, steep);
}

float sample_swell_surface_at_offset(vec2 source, float span, float offset_s, out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	float clock = wave_clock + offset_s;
	float attenuation = sample_timed_swell_orbits(source, span, clock, offset_s, displacement, gradient, mapping);
	apply_local_surface_at_offset(source, attenuation, clock, offset_s, mapping, displacement, gradient);
	return attenuation;
}

float sample_swell_surface(vec2 source, float span, out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	return sample_swell_surface_at_offset(source, span, 0.0, displacement, gradient, mapping);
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
	float scaled_depth_m = depth_m / shoreline_extent;
	float shoal = seabed_shoaling_weight(scaled_depth_m);
	float offshore = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, scaled_depth_m);
	float relative_height = height_m / max(wave_scale, 0.001);
	vec2 coastal_heights = COASTAL_WHITECAP_HEIGHT_RANGE_M - shoal * SHOAL_BREAK_HEIGHT_RELIEF_M;
	vec2 heights = mix(coastal_heights, OFFSHORE_WHITECAP_HEIGHT_RANGE_M, offshore);
	float high_water = smoothstep(heights.x, heights.y, relative_height);
	vec2 coastal_compression = COASTAL_WHITECAP_COMPRESSION - shoal * SHOAL_BREAK_COMPRESSION_RELIEF;
	vec2 compression_onset = mix(coastal_compression, OFFSHORE_WHITECAP_COMPRESSION, offshore);
	float threshold = mix(compression_onset.x, compression_onset.y, squall);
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

float hill_breaking_weight(vec2 source, vec4 hill, float wave_height, float compression, vec2 wave_slope, float depth_m) {
	float gain = hill_foam_gain(hill, normalize(ocean_wind));
	return clamp(gain * swell_breaking_weight(wave_height, compression / hill_foam_threshold(source), wave_slope, depth_m), 0.0, 1.0);
}
