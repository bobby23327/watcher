uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;

#define FULL_RIPPLE_WIND_MPS 4.0

const float GRAVITY_MPS2 = 9.81;
const float SLOPE_SECOND_MOMENT_RANGE = 0.25;
const vec2 SHORT_RIPPLE_TILE_M = vec2(5.8, 1.85);
const vec2 SHORT_RIPPLE_DRIFT_MPS = vec2(1.10, 0.54);
const float RIPPLE_SLOPE_RATIO = 0.30;
const float GALE_CAPILLARY_SLOPE_RATIO = 0.58;
const float SHORT_CHOP_SLOPE_GAIN = 0.86;
const float RESIDUAL_TRAIN_VISUAL_SCALE = 0.58;
const vec2 WINDROW_TILE_M = vec2(92.0, 8.6);
// The baked tile contains sixteen cells per axis. Each strand spans metres along the wind and centimetres across it.
const vec2 WINDROW_FILAMENT_TILE_M = vec2(39.0, 5.2);
const vec2 WINDROW_BREAKUP_TILE_M = vec2(9.7, 2.1);
const vec2 WINDROW_CROSS_PIXEL_FADE_M = vec2(0.14, 0.52);
const vec2 WINDROW_ONSET_MPS = vec2(12.0, 18.0);
const float WINDROW_DRIFT_MPS = 0.34;
const float MAX_WINDROW_COVER = 0.075;
const float CALM_WATER_ROUGHNESS = 0.038;
const float MIN_WATER_ROUGHNESS = 0.056;
const vec2 VOYAGE_RIPPLE_FADE_M = vec2(60.0, 210.0);
const vec2 FILTER_PHASE_RAD = vec2(1.1, 3.14);
const vec3 WIND_TRAIN_STEEPNESS = vec3(0.135, 0.11, 0.080);
// Half the squared sinusoid amplitude, averaged over the 0.60 + 0.40 sin(group phase) envelope.
const float WIND_TRAIN_SLOPE_POWER = 0.22 * (WIND_TRAIN_STEEPNESS.x * WIND_TRAIN_STEEPNESS.x
		+ WIND_TRAIN_STEEPNESS.y * WIND_TRAIN_STEEPNESS.y + WIND_TRAIN_STEEPNESS.z * WIND_TRAIN_STEEPNESS.z);

struct WindFace {
	vec2 slope;
	float variance;
	float base_roughness;
};

float wind_ripple_amplitude(float wind_speed_mps, float ripple_gain, float anomaly) {
	// Match Ocean's fair-wind scale so the smoothed gain cannot leave ripples after the wind drops.
	return min(ripple_gain, wind_speed_mps / FULL_RIPPLE_WIND_MPS) * (1.0 - anomaly);
}

WindFace driven_wind_face(vec3 slope_and_variance, float windy_roughness, float amplitude) {
	return WindFace(slope_and_variance.xy * amplitude, slope_and_variance.z * amplitude * amplitude,
			mix(CALM_WATER_ROUGHNESS, windy_roughness, min(amplitude, 1.0)));
}

float wind_face_roughness(WindFace face, float macro_variance, out float glint_variance) {
	const float UNRESOLVED_SLOPE_WEIGHT = 0.44;
	const float CLEAR_GLINT_BASE_FRACTION = 0.38;
	float alpha = face.base_roughness * face.base_roughness;
	float unresolved = UNRESOLVED_SLOPE_WEIGHT * (face.variance + macro_variance);
	// Both lobes integrate the same subpixel wave variance even where the clear lobe is narrower.
	glint_variance = min(1.0, CLEAR_GLINT_BASE_FRACTION * alpha * alpha + unresolved);
	return sqrt(sqrt(min(1.0, alpha * alpha + unresolved)));
}

float wind_ripple_tone(vec2 slope, vec2 wind, float foam) {
	const float RIPPLE_TONE_SLOPE = 0.16;
	const float MAX_RIPPLE_TONE = 0.22;
	// Modulate windward vs leeward micro-facets so choppy waves retain tactile tonal carving under diffuse sky.
	float facet = clamp(dot(slope, wind) / RIPPLE_TONE_SLOPE, -1.0, 1.0);
	return 1.0 + MAX_RIPPLE_TONE * facet * (1.0 - smoothstep(0.05, 0.52, foam));
}

mat2 wind_frame(vec2 direction) {
	return mat2(direction, vec2(-direction.y, direction.x));
}

vec2 wind_gust_uv(vec2 axes, float clock) {
	return axes * vec2(0.014, 0.009) - vec2(clock * 0.011, 0.0);
}

float windrow_cover(vec2 parcel, vec2 heading, float clock) {
	vec2 axes = transpose(wind_frame(heading)) * parcel;
	axes.x -= clock * WINDROW_DRIFT_MPS;
	vec2 uv = axes / WINDROW_TILE_M;
	uv.y += 0.08 * sin(TAU * (uv.x + 0.17 * uv.y));
	float convergence = texture(breakup, uv).r;
	vec2 filament_uv = axes / WINDROW_FILAMENT_TILE_M;
	filament_uv.y += 0.11 * (convergence - 0.5);
	float wall = texture(wind_sea_detail, filament_uv).b;
	vec2 seams = vec2(axes.x, axes.y + 0.045 * axes.x) / WINDROW_BREAKUP_TILE_M;
	float fragments = texture(breakup, seams + vec2(0.37, 0.23)).r;
	float height = 0.72 * wall + 0.28 * fragments;
	float threshold = mix(1.06, 0.56, smoothstep(0.42, 0.74, convergence));
	// A distant convergence zone can span several pixels after its individual filaments disappear.
	float resolved = 1.0 - smoothstep(WINDROW_CROSS_PIXEL_FADE_M.x, WINDROW_CROSS_PIXEL_FADE_M.y, fwidth(axes.y));
	// Feather edges and break streaks along the wind so Kuwahara does not sharpen windrows into solid tape bands.
	return smoothstep(threshold - 0.14, threshold + 0.18, height) * mix(0.42, 1.0, fragments) * resolved;
}

float windrow_forcing(float wind_speed_mps) {
	return smoothstep(WINDROW_ONSET_MPS.x, WINDROW_ONSET_MPS.y, wind_speed_mps);
}

vec2 wind_chop_uv(vec2 axes, float clock, float gust) {
	return (axes - vec2(clock * SHORT_RIPPLE_DRIFT_MPS.x, 0.0)) / SHORT_RIPPLE_TILE_M.x + vec2(gust, -0.37 * gust);
}

vec3 short_wave_train(vec2 axes, float clock, vec2 direction, float length_m, float steepness, float offset) {
	float k = TAU / length_m;
	float omega = sqrt(GRAVITY_MPS2 * k);
	float along = dot(axes, direction);
	float across = dot(axes, vec2(-direction.y, direction.x));
	float phase = k * along - omega * clock + offset;
	// The envelope crosses a crest at half its phase speed in deep water.
	float group_phase = 0.24 * (k * along - 0.5 * omega * clock) + 0.63 * across + offset;
	float envelope = 0.60 + 0.40 * sin(group_phase);
	float amplitude = envelope * steepness;
	float resolved = 1.0 - smoothstep(FILTER_PHASE_RAD.x, FILTER_PHASE_RAD.y, fwidth(k * along));
	float variance = 0.5 * amplitude * amplitude * (1.0 - resolved * resolved);
	if (resolved <= 0.0) return vec3(0.0, 0.0, variance);
	// Differentiate the wave packet as a whole, including its crosswind envelope.
	vec2 group_gradient = 0.24 * direction + (0.63 / k) * vec2(-direction.y, direction.x);
	vec2 slope = direction * amplitude * cos(phase) + group_gradient * (0.40 * steepness * cos(group_phase) * sin(phase));
	return vec3(slope * resolved, variance);
}

vec3 filtered_wind_slopes(vec4 sample_value, float gain) {
	vec2 slope = sample_value.rg - 0.5;
	float unresolved = max(0.0, sample_value.a * SLOPE_SECOND_MOMENT_RANGE - dot(slope, slope));
	return vec3(slope * gain, unresolved * gain * gain);
}

WindFace near_wind_heading(vec2 parcel, vec2 heading, float clock, float storm, float amplitude, float train_gain) {
	mat2 wind = wind_frame(heading);
	vec2 axes = transpose(wind) * parcel;
	float gust = texture(breakup, wind_gust_uv(axes, clock)).r;
	float gust_patch = smoothstep(0.24, 0.82, gust);
	mat2 crossing = wind_frame(vec2(0.848, 0.530));
	vec2 fine_uv = transpose(crossing) * (axes - vec2(clock * SHORT_RIPPLE_DRIFT_MPS.y, 0.0)) / SHORT_RIPPLE_TILE_M.y;
	vec3 chop = filtered_wind_slopes(texture(wind_sea_detail, wind_chop_uv(axes, clock, gust)), SHORT_CHOP_SLOPE_GAIN);
	float capillary_gain = mix(RIPPLE_SLOPE_RATIO, GALE_CAPILLARY_SLOPE_RATIO, storm);
	vec3 fine = filtered_wind_slopes(texture(wind_sea_detail, fine_uv + vec2(0.31, gust)), capillary_gain);
	vec3 trains = short_wave_train(axes, clock, vec2(0.932, -0.362), 3.85, WIND_TRAIN_STEEPNESS.x * train_gain, 1.7);
	trains += short_wave_train(axes, clock, vec2(0.714, 0.700), 2.45, WIND_TRAIN_STEEPNESS.y * train_gain, 4.1);
	trains += short_wave_train(axes, clock, vec2(0.998, 0.063), 1.38, WIND_TRAIN_STEEPNESS.z * train_gain, 0.6);
	trains *= vec3(vec2(RESIDUAL_TRAIN_VISUAL_SCALE), RESIDUAL_TRAIN_VISUAL_SCALE * RESIDUAL_TRAIN_VISUAL_SCALE);
	// Contrast smooth calm lanes against softly wind-ruffled patches so large swells retain visual breathing room.
	float strength = mix(0.76, 1.08, storm) * mix(0.48, 1.12, gust_patch);
	vec2 slope = wind * (trains.xy + chop.xy + crossing * fine.xy) * strength;
	float variance = (chop.z + fine.z + trains.z) * strength * strength;
	float base = MIN_WATER_ROUGHNESS + 0.046 * gust_patch + 0.034 * storm;
	return driven_wind_face(vec3(slope, variance), base, amplitude);
}

WindFace sample_near_wind_face(vec2 parcel, float clock, float storm, float amplitude,
		vec4 headings, float heading_blend, vec2 exposure, float train_gain) {
	if (amplitude <= 0.0) return WindFace(vec2(0.0), 0.0, CALM_WATER_ROUGHNESS);
	WindFace face = near_wind_heading(parcel, headings.zw, clock, storm, amplitude * exposure.y, train_gain);
	if (heading_blend >= 1.0) return face;
	WindFace old = near_wind_heading(parcel, headings.xy, clock, storm, amplitude * exposure.x, train_gain);
	return WindFace(mix(old.slope, face.slope, heading_blend), mix(old.variance, face.variance, heading_blend),
			mix(old.base_roughness, face.base_roughness, heading_blend));
}

WindFace sample_near_wind_face(vec2 parcel, float clock, float storm, float amplitude,
		vec4 headings, float heading_blend, vec2 exposure) {
	return sample_near_wind_face(parcel, clock, storm, amplitude, headings, heading_blend, exposure, 1.0);
}

float voyage_wind_detail_weight(float range_m) {
	return 1.0 - smoothstep(VOYAGE_RIPPLE_FADE_M.x, VOYAGE_RIPPLE_FADE_M.y, range_m);
}

vec4 sample_voyage_wind_grain(vec2 parcel, vec2 heading, float clock, mat2 gradient) {
	const float WIND_GRAIN_UV_PER_M = 0.46;
	vec2 uv = parcel * WIND_GRAIN_UV_PER_M - heading * (clock * 0.046);
	return textureGrad(wind_sea_detail, uv, gradient[0] * WIND_GRAIN_UV_PER_M, gradient[1] * WIND_GRAIN_UV_PER_M);
}

vec4 sample_voyage_wind_chop(vec2 parcel, vec2 heading, float clock, mat2 gradient) {
	// Secondary oblique metre-scale chop octave breaks smooth distant wave flanks into crisp liquid facets.
	const float WIND_CHOP_UV_PER_M = 0.145;
	mat2 cross_frame = wind_frame(vec2(0.848, -0.530)) * transpose(wind_frame(normalize(heading)));
	vec2 uv = (cross_frame * parcel) * WIND_CHOP_UV_PER_M - vec2(clock * 0.068, -clock * 0.024) + vec2(0.37, 0.61);
	mat2 grad = cross_frame * gradient * WIND_CHOP_UV_PER_M;
	return textureGrad(wind_sea_detail, uv, grad[0], grad[1]);
}

WindFace voyage_wind_face(vec4 grain, float resolved, float storm, float amplitude, float heading_blend, vec2 exposure) {
	vec3 slope = filtered_wind_slopes(grain, 0.165 + 0.215 * storm);
	float variance = slope.z + dot(slope.xy, slope.xy) * (1.0 - resolved * resolved);
	float local_amplitude = amplitude * mix(exposure.x, exposure.y, heading_blend);
	return driven_wind_face(vec3(slope.xy * resolved, variance), 0.068 + 0.082 * storm, local_amplitude);
}
