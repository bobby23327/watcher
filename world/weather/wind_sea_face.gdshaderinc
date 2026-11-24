uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;

const float GRAVITY_MPS2 = 9.81;
const float SLOPE_SECOND_MOMENT_RANGE = 0.25;
const vec2 SHORT_RIPPLE_TILE_M = vec2(4.8, 1.7);
const vec2 SHORT_RIPPLE_DRIFT_MPS = vec2(1.10, 0.54);
const float RIPPLE_SLOPE_RATIO = 0.53;
const float MIN_WATER_ROUGHNESS = 0.115;
const vec2 FILTER_PHASE_RAD = vec2(1.1, 3.14);

struct WindFace {
	vec2 slope;
	float roughness;
};

mat2 wind_frame(vec2 direction) {
	return mat2(direction, vec2(-direction.y, direction.x));
}

vec2 wind_gust_uv(vec2 axes, float clock) {
	return axes * vec2(0.014, 0.009) - vec2(clock * 0.011, 0.0);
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
	// Differentiate the wave packet as a whole, including its crosswind envelope.
	vec2 group_gradient = 0.24 * direction + (0.63 / k) * vec2(-direction.y, direction.x);
	vec2 slope = direction * amplitude * cos(phase) + group_gradient * (0.40 * steepness * cos(group_phase) * sin(phase));
	return vec3(slope * resolved, 0.5 * amplitude * amplitude * (1.0 - resolved * resolved));
}

vec3 filtered_wind_slopes(vec4 sample_value, float gain) {
	vec2 slope = sample_value.rg - 0.5;
	float unresolved = max(0.0, sample_value.a * SLOPE_SECOND_MOMENT_RANGE - dot(slope, slope));
	return vec3(slope * gain, unresolved * gain * gain);
}

WindFace sample_wind_face(vec2 axes, float clock, float gust, float storm, float calm) {
	mat2 crossing = wind_frame(vec2(0.848, 0.530));
	vec2 fine_uv = (transpose(crossing) * axes - vec2(clock * SHORT_RIPPLE_DRIFT_MPS.y, 0.0)) / SHORT_RIPPLE_TILE_M.y;
	vec3 chop = filtered_wind_slopes(texture(wind_sea_detail, wind_chop_uv(axes, clock, gust)), 1.0);
	vec3 fine = filtered_wind_slopes(texture(wind_sea_detail, fine_uv + vec2(0.31, gust)), RIPPLE_SLOPE_RATIO);
	vec3 trains = short_wave_train(axes, clock, vec2(0.932, -0.362), 3.85, 0.135, 1.7);
	trains += short_wave_train(axes, clock, vec2(0.714, 0.700), 2.45, 0.11, 4.1);
	trains += short_wave_train(axes, clock, vec2(0.998, 0.063), 1.38, 0.080, 0.6);
	float strength = mix(0.81, 1.13, storm) * mix(0.62, 1.23, gust) * (1.0 - calm);
	WindFace face;
	face.slope = (trains.xy + chop.xy + crossing * fine.xy) * strength;
	float variance = (chop.z + fine.z + trains.z) * strength * strength;
	float base = MIN_WATER_ROUGHNESS + 0.085 * gust + 0.026 * storm;
	face.roughness = mix(sqrt(sqrt(pow(base, 4.0) + 0.60 * variance)), 0.065, calm);
	return face;
}
