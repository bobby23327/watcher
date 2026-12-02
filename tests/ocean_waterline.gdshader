shader_type canvas_item;
render_mode unshaded, blend_disabled;

#define FFT_RESOLVED_SURFACE
#include "res://world/weather/crest_breaking_surface.gdshaderinc"

uniform float domain_meters;
uniform vec2 probe_origin;
uniform float probe_height_origin = 0.0;

const int PROBE_WATERLINE = 0;
const int PROBE_PIT_BANK = 2;
const int PROBE_MACRO_FIELD = 3;
const int PROBE_RESOLVED_PARITY = 4;
uniform int probe_mode;
uniform vec2 pit_bank_center;
uniform vec2 seam_axis;
uniform vec2 seam_pitch_origin;
const float SEAM_SIDE_METERS = 0.001;

vec2 crest_signals(vec2 source) {
	vec3 displacement;
	vec2 gradient;
	mat2 mapping, unrestricted_mapping;
	vec4 hill;
	sample_breaking_surface(source, swell_grid_span_at(source), wave_clock, displacement, gradient, mapping, hill, unrestricted_mapping);
	float compression = 1.0 - determinant(unrestricted_mapping);
	float depth_m = coastal_bed_depth_m(source + displacement.xz);
	float breaker = parcel_breaking_weight(source, hill, displacement.y, unrestricted_mapping, gradient, depth_m);
	return vec2(compression, breaker);
}

vec4 boundary_probe(vec2 source) {
	float pitch = seam_pitch_origin.x;
	float origin = seam_pitch_origin.y;
	vec2 aligned = round((source - origin) / pitch) * pitch + origin;
	vec2 seam = mix(source, aligned, seam_axis);
	vec2 before = seam - seam_axis * SEAM_SIDE_METERS;
	vec2 after = seam + seam_axis * SEAM_SIDE_METERS;
	vec2 earlier = crest_signals(before);
	vec2 later = crest_signals(after);
	return vec4(abs(later - earlier), max(earlier.y, later.y), 1.0);
}

vec4 waterline_probe(vec2 source) {
	// Match Ocean.SampleHeight, which uses a fixed sampling pitch even far from the observer.
	const float SIMULATION_PITCH_M = 0.22;
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	vec4 compression, hill;
	vec3 short_form;
	float attenuation = sample_unlimited_hill_swell_orbits(source, SIMULATION_PITCH_M, wave_clock, 0.0,
			displacement, gradient, mapping, compression, short_form, hill);
	apply_ocean_orbit_limit(ocean_orbit_limit_at_pitch(displacement.xz, vec2(SIMULATION_PITCH_M), vec2(0.0)), displacement, mapping);
	apply_local_surface(source, attenuation, wave_clock, mapping, displacement, gradient);
	vec2 displaced_xz = source + displacement.xz;
	displacement.y += tide_mean_surface(displaced_xz, attenuation).x;
	displacement.y += attenuation * rock_climb(displaced_xz, rock_section(displaced_xz, displacement.y).x, wave_clock);
	vec2 barrier = tide_pool_barrier(displaced_xz);
	if (barrier.g > 0.0 && u_WaveEnvelope <= barrier.r)
		displacement.y = tide_pool_state(displaced_xz).r;
	displacement.y -= probe_height_origin;
	return vec4(displacement, 1.0);
}

vec4 pit_bank_probe(vec2 p) {
	vec2 offset = vec2(SEAM_SIDE_METERS, 0.0);
	float dx = abs(tide_wave_at_source(p + offset) - tide_wave_at_source(p - offset));
	float dz = abs(tide_wave_at_source(p + offset.yx) - tide_wave_at_source(p - offset.yx));
	return vec4(tide_wave_at_source(p), tide_pool_barrier(p).g, max(dx, dz), 1.0);
}

vec4 fft_resolved_parity(vec2 position) {
	float texel_height = 1.0 / float(textureSize(fft_sea_field, 0).y);
	vec2 uv = vec2(position.x, mix(0.5 * texel_height, 0.5 - 0.5 * texel_height, position.y));
	float weight = fft_snapshot_timing.x;
	vec4 earlier = textureLod(fft_sea_field, uv, 0.0);
	vec4 later = textureLod(fft_sea_field, uv + vec2(0.0, 0.5), 0.0);
	vec4 diff = abs(textureLod(fft_resolved_surface, vec2(uv.x, 2.0 * uv.y), 0.0) - mix(earlier, later, weight));
	return vec4(max(max(diff.x, diff.y), max(diff.z, diff.w)), 0.0, 0.0, 1.0);
}

void fragment() {
	vec2 source = probe_origin + (UV - 0.5) * domain_meters;
	if (probe_mode == PROBE_MACRO_FIELD) COLOR = vec4(ocean_hill_sample(source).xyz - vec3(probe_height_origin, 0.0, 0.0), 1.0);
	else if (probe_mode == PROBE_PIT_BANK) COLOR = pit_bank_probe(source + pit_bank_center);
	else if (probe_mode == PROBE_WATERLINE) COLOR = waterline_probe(source);
	else if (probe_mode == PROBE_RESOLVED_PARITY) COLOR = fft_resolved_parity(UV);
	else COLOR = boundary_probe(source);
}
