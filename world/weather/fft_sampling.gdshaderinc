#include "res://world/weather/fft_atlas_layout.gdshaderinc"

uniform sampler2D fft_sea_field : hint_default_black, repeat_enable, filter_linear;
#ifdef FFT_SHORE_LOOKBACK
uniform sampler2D fft_previous_endpoint : hint_default_black, repeat_enable, filter_linear;
uniform bool fft_has_previous_endpoint = false;
#endif
#ifdef FFT_RESOLVED_SURFACE
uniform sampler2D fft_resolved_surface : hint_default_black, repeat_enable, filter_linear;
uniform float fft_resolved_blend = -1.0;
#endif
// Keeping the blend and interval local preserves fractional wave steps during long voyages.
uniform vec2 fft_snapshot_timing = vec2(0.0, 1.0);
uniform vec2 fft_sea_gains = vec2(0.0);
uniform vec2 fft_detail_rms_m = vec2(-1.0);
uniform vec2 fft_domain_m = vec2(512.0, 80.0);
// Periods of the two short-wave tiles, followed by their wavelengths for spatial filtering.
uniform vec4 fft_detail_scale_m = vec4(24.0, 8.0, 4.0, 1.4);
uniform sampler2D swell_shelter_field : hint_default_white, repeat_disable, filter_linear;
uniform vec4 swell_shelter_domain = vec4(0.0);
uniform float swell_shelter_blend = 1.0;

uniform vec4 cross_sea_primary = vec4(0.0);
uniform vec4 cross_sea_secondary = vec4(0.0);
uniform sampler2D cross_shelter_field : hint_default_white, repeat_disable, filter_linear;
uniform float cross_shelter_blend = 1.0;

#define FFT_DOMAIN_M fft_domain_m
const float FFT_SHORT_PEAK_M = 10.0;
const float CROSS_SEA_GRAVITY_MPS2 = 9.81;
uniform float fft_swell_peak_m = 76.8;
const vec2 FFT_LOD_PHASE_STEP = vec2(1.2, 2.8);
const mat3 FFT_NOMINAL_WIND_GAINS = mat3(vec3(1.0, 0.0, 0.0), vec3(1.0, 0.0, 0.0), vec3(1.0, 0.0, 0.0));

struct WaveOrbitBand {
	vec3 displacement;
	vec2 slope;
	mat2 mapping;
};

struct BandedWaveOrbit {
	WaveOrbitBand swell;
	WaveOrbitBand wind;
	WaveOrbitBand detail;
};

BandedWaveOrbit empty_banded_wave_orbit() {
	WaveOrbitBand zero = WaveOrbitBand(vec3(0.0), vec2(0.0), mat2(1.0));
	return BandedWaveOrbit(zero, zero, zero);
}

vec4 fft_peak_wavenumbers() {
	return TAU / vec4(fft_swell_peak_m, FFT_SHORT_PEAK_M, fft_detail_scale_m.zw);
}

vec4 fft_band_gains() {
	vec2 detail = fft_has_detail_bands(textureSize(fft_sea_field, 0)) ? fft_short_gains(fft_sea_gains.y, fft_detail_rms_m).yz : vec2(0.0);
	return vec4(fft_sea_gains, detail);
}

vec4 fft_interpolated_texel(vec2 uv, float blend) {
#ifdef FFT_RESOLVED_SURFACE
	// Bilinear filtering and the temporal blend commute on the padded snapshot rows.
	if (abs(blend - fft_resolved_blend) <= 0.000001)
		return textureLod(fft_resolved_surface, vec2(uv.x, 2.0 * uv.y), 0.0);
#endif
	vec4 earlier = textureLod(fft_sea_field, uv, 0.0);
#ifdef FFT_SHORE_LOOKBACK
	if (blend < 0.0 && fft_has_previous_endpoint) {
		vec4 previous = textureLod(fft_previous_endpoint, vec2(uv.x, 2.0 * uv.y), 0.0);
		return mix(earlier, previous, -blend);
	}
#endif
	vec4 later = textureLod(fft_sea_field, uv + vec2(0.0, 0.5), 0.0);
	return mix(earlier, later, blend);
}

float fft_blend_at_offset(float offset_s) {
	// A skipped snapshot may leave no older endpoint. Bound the estimate to one interval of travel.
	return clamp(fft_snapshot_timing.x + offset_s / fft_snapshot_timing.y, -1.0, 1.0);
}

vec3 fft_interpolated_field(vec2 uv, float blend) {
	return fft_interpolated_texel(uv, blend).rgb;
}

vec2 fft_tile_uv(vec2 source, float domain_m, float tile_row) {
	return fft_atlas_uv(source, domain_m, tile_row, vec2(textureSize(fft_sea_field, 0)));
}

vec2 fft_layer_step() {
	return vec2(0.0, FFT_LAYER_ROWS / float(textureSize(fft_sea_field, 0).y));
}

vec3 fft_wind_displacement(vec2 source, float blend) {
	vec3 gains = fft_band_gains().yzw;
	if (all(lessThanEqual(gains, vec3(0.0)))) return vec3(0.0);
	vec3 domains = vec3(FFT_DOMAIN_M.y, fft_detail_scale_m.xy);
	return mix(fft_wind_snapshot(fft_sea_field, source, domains, gains, 0),
			fft_wind_snapshot(fft_sea_field, source, domains, gains, 1), blend);
}

float fft_band_compression(vec2 orbit, mat2 horizontal, vec3 gain) {
	return 1.0 - determinant(mat2(1.0) + horizontal * gain.x + outerProduct(orbit, gain.yz));
}

void accumulate_fft_cascade(vec2 source, float domain_m, float tile_row, float blend, vec3 amplitude, float frequency, bool derivatives,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping, out float curvature) {
	vec2 uv = fft_tile_uv(source * frequency, domain_m, tile_row);
	vec4 node = fft_interpolated_texel(uv, blend);
	vec3 orbit = node.rgb * amplitude;
	curvature = node.a * amplitude.y * frequency * frequency;
	displacement += orbit;
	if (!derivatives) return;
	// Filtering nodal derivatives keeps compression continuous as a breaking front crosses FFT cells.
	vec2 layer_step = fft_layer_step();
	vec3 dx = fft_interpolated_field(uv + layer_step, blend) * amplitude * frequency;
	vec3 dz = fft_interpolated_field(uv + 2.0 * layer_step, blend) * amplitude * frequency;
	gradient += vec2(dx.y, dz.y);
	mapping[0] += dx.xz;
	mapping[1] += dz.xz;
}

float directional_transmission(sampler2D field, float blend, vec2 uv) {
	vec2 history = textureLod(field, uv, 0.0).rg;
	return mix(history.x, history.y, blend);
}

void apply_local_fft_gain(vec3 gain, inout vec3 displacement, inout vec2 slope, inout mat2 mapping) {
	// The gradients and orbital compression include the change in amplitude across a patch boundary.
	slope = slope * gain.x + displacement.y * gain.yz;
	mapping = mat2(1.0) + (mapping - mat2(1.0)) * gain.x;
	mapping[0] += displacement.xz * gain.y;
	mapping[1] += displacement.xz * gain.z;
	displacement *= gain.x;
}

float accumulate_wind_cascade(vec2 source, float domain, float tile, float blend, vec3 axes, vec2 gains,
		vec3 tide_gain, float frequency, vec3 coast, vec3 local_gain, bool derivatives, inout vec3 orbit, inout vec2 slope,
		inout mat2 mapping, out float curvature) {
	vec3 b = vec3(0.0);
	vec2 gb = vec2(0.0);
	mat2 jb = mat2(1.0);
	float sampled_frequency = coast.x <= 0.0 ? 1.0 : frequency;
	float gain = coast.x <= 0.0 ? gains.x : gains.y;
	accumulate_fft_cascade(source, domain, tile, blend, axes * gain,
			sampled_frequency, derivatives, b, gb, jb, curvature);
	if (frequency != 1.0 && coast.x > 0.0 && coast.x < 1.0) {
		// Independent phases meet at the survey edge. Differentiate the cross-fade as well as each train.
		vec3 a = vec3(0.0);
		vec2 ga = vec2(0.0);
		mat2 ja = mat2(1.0);
		float coastal_curvature;
		accumulate_fft_cascade(source, domain, tile, blend, axes * gains.x, 1.0,
				derivatives, a, ga, ja, coastal_curvature);
		vec3 difference = b - a;
		curvature = mix(coastal_curvature, curvature, coast.x);
		b = mix(a, b, coast.x);
		gb = mix(ga, gb, coast.x) + difference.y * coast.yz;
		jb[0] = mix(ja[0], jb[0], coast.x) + difference.xz * coast.y;
		jb[1] = mix(ja[1], jb[1], coast.x) + difference.xz * coast.z;
	}
	if (local_gain.x < 1.0) {
		apply_local_fft_gain(local_gain, b, gb, jb);
		curvature *= local_gain.x;
	}
	orbit += b;
	slope += gb;
	mapping += jb - mat2(1.0);
	return derivatives ? fft_band_compression(b.xz, jb - mat2(1.0), tide_gain) : 0.0;
}

float shelter_offshore_swell(sampler2D field, float blend, vec2 source, bool derivatives,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	vec2 uv = (source - swell_shelter_domain.xy) * swell_shelter_domain.zw;
	if (swell_shelter_domain.z <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return 1.0;
	float transmission = directional_transmission(field, blend, uv);
	if (transmission >= 1.0) return 1.0;
	if (!derivatives) {
		displacement *= transmission;
		return transmission;
	}
	vec2 texel = 1.0 / vec2(textureSize(field, 0));
	vec2 delta = vec2(directional_transmission(field, blend, uv + vec2(texel.x, 0.0)) - directional_transmission(field, blend, uv - vec2(texel.x, 0.0)),
			directional_transmission(field, blend, uv + vec2(0.0, texel.y)) - directional_transmission(field, blend, uv - vec2(0.0, texel.y)));
	vec2 slope = delta * swell_shelter_domain.zw / (2.0 * texel);
	// Compression and normals include the change in transmitted amplitude across the edge of the lee.
	mapping[0] = mix(vec2(1.0, 0.0), mapping[0], transmission) + displacement.xz * slope.x;
	mapping[1] = mix(vec2(0.0, 1.0), mapping[1], transmission) + displacement.xz * slope.y;
	gradient = gradient * transmission + displacement.y * slope;
	displacement *= transmission;
	return transmission;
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

float add_cross_peak(vec4 mode, vec2 source, float span, float choppiness, float offset_s,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	float gain = 1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, span * length(mode.xy));
	vec2 orbit;
	mode.z -= sqrt(CROSS_SEA_GRAVITY_MPS2 * length(mode.xy)) * offset_s;
	vec3 peak = cross_sea_orbit(mode, source, orbit) * gain;
	displacement += peak * vec3(choppiness, 1.0, choppiness);
	gradient += mode.xy * (gain * orbit.x);
	vec2 horizontal_slope = -normalize(mode.xy) * (gain * orbit.y * choppiness);
	mapping[0] += horizontal_slope * mode.x;
	mapping[1] += horizontal_slope * mode.y;
	return peak.y * dot(mode.xy, mode.xy);
}

float add_crossing_swell(vec2 source, float span, float choppiness, float offset_s, bool derivatives,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	vec3 secondary = vec3(0.0);
	vec2 slope = vec2(0.0);
	mat2 jacobian = mat2(1.0);
	float curvature = add_cross_peak(cross_sea_secondary, source, span, choppiness, offset_s, secondary, slope, jacobian);
	float transmission = shelter_offshore_swell(cross_shelter_field, cross_shelter_blend, source, derivatives, secondary, slope, jacobian);
	displacement += secondary;
	gradient += slope;
	mapping += jacobian - mat2(1.0);
	return curvature * transmission;
}

float sample_fft_swell(vec2 source, float span, float offset_s, float gain, float blend, vec3 axes, bool derivatives,
		out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	displacement = vec3(0.0);
	gradient = vec2(0.0);
	mapping = mat2(1.0);
	float curvature = 0.0;
	if (gain > 0.0)
		accumulate_fft_cascade(source, FFT_DOMAIN_M.x, 0.0, blend, axes * gain, 1.0,
				derivatives, displacement, gradient, mapping, curvature);
	if (cross_sea_primary.w > 0.0)
		curvature += add_cross_peak(cross_sea_primary, source, span, axes.x, offset_s, displacement, gradient, mapping);
	if (gain > 0.0 || cross_sea_primary.w > 0.0)
		curvature *= shelter_offshore_swell(swell_shelter_field, swell_shelter_blend, source, derivatives, displacement, gradient, mapping);
	if (cross_sea_secondary.w > 0.0)
		curvature += add_crossing_swell(source, span, axes.x, offset_s, derivatives, displacement, gradient, mapping);
	return curvature;
}

void sample_banded_fft_orbits_at_offset(vec2 source, float span, float offset_s, float choppiness, vec3 tide_gain,
		float wind_frequency, vec3 coast, mat3 local_wind_gains, bool derivatives,
		out BandedWaveOrbit bands, out vec4 compression, out vec4 curvature) {
	float blend = offset_s == 0.0 ? fft_snapshot_timing.x : fft_blend_at_offset(offset_s);
	vec4 phase_step = span * fft_peak_wavenumbers() * vec4(1.0, vec3(wind_frequency));
	vec4 gains = fft_band_gains() * (1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, phase_step));
	vec3 coastal_gains = gains.yzw;
	if (wind_frequency != 1.0 && coast.x < 1.0)
		coastal_gains = fft_band_gains().yzw * (1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, span * fft_peak_wavenumbers().yzw));
	vec3 axes = vec3(choppiness, 1.0, choppiness);
	bands = empty_banded_wave_orbit();
	curvature = vec4(sample_fft_swell(source, span, offset_s, gains.x, blend, axes, derivatives,
			bands.swell.displacement, bands.swell.slope, bands.swell.mapping), 0.0, 0.0, 0.0);
	compression = vec4(fft_band_compression(bands.swell.displacement.xz, bands.swell.mapping - mat2(1.0), tide_gain), 0.0, 0.0, 0.0);
	if (max(gains.y, coastal_gains.x) * local_wind_gains[0].x > 0.0) compression.y = accumulate_wind_cascade(source, FFT_DOMAIN_M.y, FFT_TILE_ROWS, blend,
			axes, vec2(coastal_gains.x, gains.y), tide_gain, wind_frequency, coast, local_wind_gains[0], derivatives,
			bands.wind.displacement, bands.wind.slope, bands.wind.mapping, curvature.y);
	if (max(gains.z, coastal_gains.y) * local_wind_gains[1].x > 0.0) compression.z = accumulate_wind_cascade(source, fft_detail_scale_m.x, 2.0 * FFT_TILE_ROWS, blend,
			axes, vec2(coastal_gains.y, gains.z), tide_gain, wind_frequency, coast, local_wind_gains[1], derivatives,
			bands.detail.displacement, bands.detail.slope, bands.detail.mapping, curvature.z);
	if (max(gains.w, coastal_gains.z) * local_wind_gains[2].x > 0.0) compression.w = accumulate_wind_cascade(source, fft_detail_scale_m.y, 3.0 * FFT_TILE_ROWS, blend,
			axes, vec2(coastal_gains.z, gains.w), tide_gain, wind_frequency, coast, local_wind_gains[2], derivatives,
			bands.detail.displacement, bands.detail.slope, bands.detail.mapping, curvature.w);
}

void sum_wave_orbit_bands(BandedWaveOrbit bands, out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	displacement = bands.swell.displacement + bands.wind.displacement + bands.detail.displacement;
	gradient = bands.swell.slope + bands.wind.slope + bands.detail.slope;
	mapping = bands.swell.mapping + (bands.wind.mapping - mat2(1.0)) + (bands.detail.mapping - mat2(1.0));
}

void sample_fft_orbits_with_short_form_at_offset(vec2 source, float span, float offset_s, float choppiness, float tide_gain,
		float wind_frequency, vec3 coast, mat3 local_wind_gains, bool derivatives,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec4 compression, out vec3 short_form, out vec4 curvature) {
	BandedWaveOrbit bands;
	sample_banded_fft_orbits_at_offset(source, span, offset_s, choppiness, vec3(tide_gain, 0.0, 0.0), wind_frequency, coast,
			local_wind_gains, derivatives, bands, compression, curvature);
	sum_wave_orbit_bands(bands, displacement, gradient, mapping);
	short_form = vec3(bands.detail.slope, bands.detail.displacement.y);
}

void sample_fft_orbits_with_short_form(vec2 source, float span, float choppiness, float tide_gain, float wind_frequency, vec3 coast,
		mat3 local_wind_gains, bool derivatives,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec4 compression, out vec3 short_form, out vec4 curvature) {
	sample_fft_orbits_with_short_form_at_offset(source, span, 0.0, choppiness, tide_gain, wind_frequency, coast,
			local_wind_gains, derivatives, displacement, gradient, mapping, compression, short_form, curvature);
}

void sample_fft_orbits(vec2 source, float span, float choppiness, float tide_gain, bool derivatives,
		out vec3 displacement, out vec2 gradient, out mat2 mapping, out vec4 compression) {
	vec3 short_form;
	vec4 curvature;
	sample_fft_orbits_with_short_form(source, span, choppiness, tide_gain, 1.0, vec3(1.0, 0.0, 0.0),
			FFT_NOMINAL_WIND_GAINS, derivatives, displacement, gradient, mapping, compression, short_form, curvature);
}
