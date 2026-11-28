#include "res://world/weather/special/special_sea.gdshaderinc"

uniform vec3 special_sea_state = vec3(0.0);
uniform sampler2D special_sea_parameters : hint_default_black, repeat_disable, filter_nearest;
uniform sampler2D fft_sea_field : hint_default_black, repeat_enable, filter_linear;
uniform vec2 fft_sea_times = vec2(0.0, 1.0);
uniform vec2 fft_sea_gains = vec2(0.0);
uniform vec2 fft_domain_m = vec2(384.0, 80.0);
uniform sampler2D swell_shelter_field : hint_default_white, repeat_disable, filter_linear;
uniform vec4 swell_shelter_domain = vec4(0.0);
uniform float swell_shelter_blend = 1.0;

uniform float cross_sea_clock = 0.0;
uniform vec4 cross_sea_primary = vec4(0.0);
uniform vec4 cross_sea_secondary = vec4(0.0);
uniform sampler2D cross_shelter_field : hint_default_white, repeat_disable, filter_linear;
uniform float cross_shelter_blend = 1.0;

const float FFT_GRID_SIDE = 64.0;
const float FFT_LAYER_ROWS = FFT_GRID_SIDE + 1.0;
const float FFT_TILE_ROWS = 3.0 * FFT_LAYER_ROWS;
const float FFT_ATLAS_ROWS = 4.0 * FFT_TILE_ROWS;
const vec2 FFT_ATLAS_LAYER_STEP = vec2(0.0, FFT_LAYER_ROWS / FFT_ATLAS_ROWS);
#define FFT_DOMAIN_M fft_domain_m
const float FFT_SHORT_PEAK_M = 10.0;
uniform float fft_swell_peak_m = 76.8;
const vec2 FFT_LOD_PHASE_STEP = vec2(1.2, 2.8);

float fft_snapshot_blend(float clock) {
	float duration = fft_sea_times.y - fft_sea_times.x;
	return duration > 0.0 ? clamp((clock - fft_sea_times.x) / duration, 0.0, 1.0) : 0.0;
}

vec2 fft_peak_wavenumbers() {
	return TAU / vec2(fft_swell_peak_m, FFT_SHORT_PEAK_M);
}

vec4 fft_interpolated_texel(vec2 uv, float blend) {
	vec4 earlier = textureLod(fft_sea_field, uv, 0.0);
	vec4 later = textureLod(fft_sea_field, uv + vec2(0.0, 0.5), 0.0);
	return mix(earlier, later, blend);
}

vec3 fft_interpolated_field(vec2 uv, float blend) {
	return fft_interpolated_texel(uv, blend).rgb;
}

vec2 fft_tile_uv(vec2 source, float domain_m, float tile_row) {
	vec2 grid = fract(source / domain_m) * FFT_GRID_SIDE;
	return (grid + vec2(0.5, 0.5 + tile_row)) / vec2(FFT_GRID_SIDE, FFT_ATLAS_ROWS);
}

void accumulate_fft_cascade(vec2 source, float domain_m, float tile_row, float blend, vec3 amplitude,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	vec2 uv = fft_tile_uv(source, domain_m, tile_row);
	displacement += fft_interpolated_field(uv, blend) * amplitude;
	// Filtering nodal derivatives keeps compression continuous as a breaking front crosses FFT cells.
	vec3 dx = fft_interpolated_field(uv + FFT_ATLAS_LAYER_STEP, blend) * amplitude;
	vec3 dz = fft_interpolated_field(uv + 2.0 * FFT_ATLAS_LAYER_STEP, blend) * amplitude;
	gradient += vec2(dx.y, dz.y);
	mapping[0] += dx.xz;
	mapping[1] += dz.xz;
}

float directional_transmission(sampler2D field, float blend, vec2 uv) {
	vec2 history = textureLod(field, uv, 0.0).rg;
	return mix(history.x, history.y, blend);
}

void shelter_offshore_swell(sampler2D field, float blend, vec2 source, inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	vec2 uv = (source - swell_shelter_domain.xy) * swell_shelter_domain.zw;
	if (swell_shelter_domain.z <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return;
	float transmission = directional_transmission(field, blend, uv);
	if (transmission >= 1.0) return;
	vec2 texel = 1.0 / vec2(textureSize(field, 0));
	vec2 delta = vec2(directional_transmission(field, blend, uv + vec2(texel.x, 0.0)) - directional_transmission(field, blend, uv - vec2(texel.x, 0.0)),
			directional_transmission(field, blend, uv + vec2(0.0, texel.y)) - directional_transmission(field, blend, uv - vec2(0.0, texel.y)));
	vec2 slope = delta * swell_shelter_domain.zw / (2.0 * texel);
	// Compression and normals include the change in transmitted amplitude across the edge of the lee.
	mapping[0] = mix(vec2(1.0, 0.0), mapping[0], transmission) + displacement.xz * slope.x;
	mapping[1] = mix(vec2(0.0, 1.0), mapping[1], transmission) + displacement.xz * slope.y;
	gradient = gradient * transmission + displacement.y * slope;
	displacement *= transmission;
}

float swell_transmission(vec2 uv) {
	return directional_transmission(swell_shelter_field, swell_shelter_blend, uv);
}

vec3 cross_sea_orbit(vec4 mode, vec2 source, out vec2 phase_orbit) {
	float phase = dot(mode.xy, source) + mode.z;
	phase_orbit = vec2(-sin(phase), cos(phase)) * mode.w;
	vec2 horizontal = normalize(mode.xy) * phase_orbit.x;
	return vec3(horizontal.x, phase_orbit.y, horizontal.y);
}

vec3 cross_sea_displacement(vec2 source) {
	if (cross_sea_primary.w == 0.0) return vec3(0.0);
	vec2 uv = (source - swell_shelter_domain.xy) * swell_shelter_domain.zw;
	vec2 gain = vec2(1.0);
	if (swell_shelter_domain.z > 0.0 && all(equal(uv, clamp(uv, vec2(0.0), vec2(1.0))))) {
		gain = vec2(swell_transmission(uv), directional_transmission(cross_shelter_field, cross_shelter_blend, uv));
	}
	vec2 orbit;
	vec3 primary = cross_sea_orbit(cross_sea_primary, source, orbit);
	return primary * gain.x + cross_sea_orbit(cross_sea_secondary, source, orbit) * gain.y;
}

void add_cross_peak(vec4 mode, vec2 source, float span, float choppiness, float clock,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	float gain = 1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, span * length(mode.xy));
	vec2 orbit;
	mode.z -= sqrt(9.81 * length(mode.xy)) * (clock - cross_sea_clock);
	vec3 peak = cross_sea_orbit(mode, source, orbit) * gain;
	displacement += peak * vec3(choppiness, 1.0, choppiness);
	gradient += mode.xy * (gain * orbit.x);
	vec2 horizontal_slope = -normalize(mode.xy) * (gain * orbit.y * choppiness);
	mapping[0] += horizontal_slope * mode.x;
	mapping[1] += horizontal_slope * mode.y;
}

void add_crossing_swell(vec2 source, float span, float choppiness, float clock,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	vec3 secondary = vec3(0.0);
	vec2 slope = vec2(0.0);
	mat2 jacobian = mat2(1.0);
	add_cross_peak(cross_sea_secondary, source, span, choppiness, clock, secondary, slope, jacobian);
	shelter_offshore_swell(cross_shelter_field, cross_shelter_blend, source, secondary, slope, jacobian);
	displacement += secondary;
	gradient += slope;
	mapping += jacobian - mat2(1.0);
}

vec3 special_sea_orbit(vec2 source, float clock, vec3 background) {
	if (special_sea_state.x == 0.0) return background;
	SeaWaveShape wave = special_sea_shape(special_sea_parameters, int(special_sea_state.x), special_sea_state.y, source, clock);
	return background * wave.gain + wave.displacement;
}

void apply_special_sea(vec2 source, float clock, vec3 axes, inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	SeaWaveShape wave = special_sea_shape(special_sea_parameters, int(special_sea_state.x), special_sea_state.y, source, clock);
	mapping = mat2(1.0) + (mapping - mat2(1.0)) * wave.gain;
	mapping[0] += displacement.xz * wave.gain_gradient.x + wave.dx.xz * axes.xz;
	mapping[1] += displacement.xz * wave.gain_gradient.y + wave.dz.xz * axes.xz;
	gradient = gradient * wave.gain + displacement.y * wave.gain_gradient + vec2(wave.dx.y, wave.dz.y);
	displacement = displacement * wave.gain + wave.displacement * axes;
}

void sample_fft_orbits(vec2 source, float span, float clock, float choppiness,
		out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	displacement = vec3(0.0);
	gradient = vec2(0.0);
	mapping = mat2(vec2(1.0, 0.0), vec2(0.0, 1.0));
	float t = fft_snapshot_blend(clock);
	vec2 gains = fft_sea_gains * (1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, span * fft_peak_wavenumbers()));
	vec3 axes = vec3(choppiness, 1.0, choppiness);
	if (gains.x > 0.0) {
		accumulate_fft_cascade(source, FFT_DOMAIN_M.x, 0.0, t, axes * gains.x, displacement, gradient, mapping);
	}
	if (cross_sea_primary.w > 0.0)
		add_cross_peak(cross_sea_primary, source, span, choppiness, clock, displacement, gradient, mapping);
	if (gains.x > 0.0 || cross_sea_primary.w > 0.0)
		shelter_offshore_swell(swell_shelter_field, swell_shelter_blend, source, displacement, gradient, mapping);
	if (cross_sea_secondary.w > 0.0)
		add_crossing_swell(source, span, choppiness, clock, displacement, gradient, mapping);
	if (gains.y > 0.0) {
		accumulate_fft_cascade(source, FFT_DOMAIN_M.y, FFT_TILE_ROWS, t, axes * gains.y, displacement, gradient, mapping);
	}
	if (special_sea_state.x != 0.0) apply_special_sea(source, clock, axes, displacement, gradient, mapping);
}
