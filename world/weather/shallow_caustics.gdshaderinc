#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/wind_sea_face.gdshaderinc"

uniform float caustic_strength = 0.0;
uniform vec4 ripple_headings = vec4(1.0, 0.0, 1.0, 0.0);
uniform float ripple_blend = 1.0;

const float AIR_TO_WATER_IOR = 1.0 / 1.333;
const float CAUSTIC_FILTER_M = 0.08;
const float OVERCAST_FILTER_M = 0.16;
const vec2 CAUSTIC_FADE_DEPTH_M = vec2(3.0, 7.0);
const float MIN_BUNDLE_AREA = 0.45;
varying vec3 caustic_parcel_depth;

float shelf_parcel_depth(vec3 bed, vec2 source, float local_wave, out vec2 residual, out mat2 mapping) {
	vec3 orbit;
	vec2 gradient;
	float attenuation = sample_swell_orbits_at(source, swell_grid_span_at(source), wave_clock, orbit, gradient, mapping);
	residual = source + orbit.xz - bed.xz;
	return mix(u_WaveEnvelope, u_TideLevel + offshore_height(bed.xz), attenuation) + orbit.y + attenuation * local_wave - bed.y;
}

vec3 connected_shelf_parcel(vec3 bed) {
	vec2 source = bed.xz, residual;
	mat2 mapping;
	float local_wave = particle_wave_surface(bed.xz, wave_clock).x;
	float depth = shelf_parcel_depth(bed, source, local_wave, residual, mapping);
	vec3 best = vec3(source - residual, depth);
	if (abs(depth) >= 2.0) return best;
	float error = dot(residual, residual);
	// The parcel which reaches the sand can originate on the opposite side of a sill.
	for (int i = 0; i < 7; i++) {
		if (error < 0.000001) break;
		source -= i < 3 ? residual : ocean_parcel_step(mapping, residual);
		depth = shelf_parcel_depth(bed, source, local_wave, residual, mapping);
		float next_error = dot(residual, residual);
		if (next_error < error) { error = next_error; best = vec3(source, depth); }
	}
	return best;
}

vec3 shelf_receiver(vec3 bed, bool sunlight, bool afterwash) {
	if (!sunlight && !afterwash) return vec3(0.0);
	vec2 barrier = tide_pool_barrier(bed.xz);
	if (barrier.g > 0.0 && u_WaveEnvelope <= barrier.r) return vec3(bed.xz, tide_pool_state(bed.xz).r - bed.y);
	float mean_depth = u_TideLevel + offshore_height(bed.xz) - bed.y;
	const float CREST_MARGIN_M = 8.0;
	if (mean_depth < -CREST_MARGIN_M || mean_depth > CREST_MARGIN_M + (sunlight ? CAUSTIC_FADE_DEPTH_M.y : 0.0))
		return vec3(bed.xz, mean_depth);
	vec3 parcel = connected_shelf_parcel(bed);
	parcel.z = shore_backwash_height(bed.xz, bed.y + parcel.z) - bed.y;
	if (rock_chart.z > 0.0 && rock_lap_activity > 0.0) {
		float wall_distance = rock_section(bed.xz, bed.y + parcel.z).x;
		parcel.z += tide_wave_at_source(parcel.xy) * rock_climb(bed.xz, wall_distance, wave_clock);
	}
	return parcel;
}

vec3 caustic_receiver(vec3 bed, float solar_elevation) {
	return shelf_receiver(bed, caustic_strength > 0.0 && solar_elevation > 0.0, false);
}

float focused_sun(vec2 surface, vec2 heading, float focus_m, float filter_m) {
	vec2 axes = transpose(wind_frame(heading)) * surface;
	float gust = textureLod(breakup, wind_gust_uv(axes, wave_clock), 0.0).r;
	vec2 uv = wind_chop_uv(axes, wave_clock, gust);
	float step_uv = filter_m / SHORT_RIPPLE_TILE_M.x;
	float lod = log2(step_uv * float(textureSize(wind_sea_detail, 0).x));
	vec2 slope = textureLod(wind_sea_detail, uv, lod).rg;
	vec2 dx = textureLod(wind_sea_detail, uv + vec2(step_uv, 0.0), lod).rg - slope;
	vec2 dz = textureLod(wind_sea_detail, uv + vec2(0.0, step_uv), lod).rg - slope;
	// The area of a refracted bundle on the bed varies with the spatial derivative of the surface slope.
	mat2 footprint = mat2(vec2(1.0, 0.0), vec2(0.0, 1.0)) + mat2(dx, dz) * (focus_m / filter_m);
	float area = determinant(footprint);
	// A finite light bundle keeps crossing rays from producing a singular, flat-topped highlight.
	return sqrt(1.0 + MIN_BUNDLE_AREA * MIN_BUNDLE_AREA) * inversesqrt(area * area + MIN_BUNDLE_AREA * MIN_BUNDLE_AREA);
}

// Direct sun forms narrow bands. A broad, bright cloud deck leaves a softer variation in transmitted skylight.
vec2 shallow_light_gains(vec3 parcel_depth, vec3 to_sun, float sun_transmission) {
	if (caustic_strength <= 0.0 || to_sun.y <= 0.0) return vec2(1.0);
	float depth = parcel_depth.z;
	float cosine = sqrt(1.0 - AIR_TO_WATER_IOR * AIR_TO_WATER_IOR * dot(to_sun.xz, to_sun.xz));
	float direct = smoothstep(0.015, 0.25, sun_transmission);
	vec2 entry = parcel_depth.xy + to_sun.xz * (direct * AIR_TO_WATER_IOR * depth / cosine);
	float pixel_m = max(length(dFdx(entry)), length(dFdy(entry)));
	float weight = smoothstep(0.0, 0.35, depth) * (1.0 - smoothstep(CAUSTIC_FADE_DEPTH_M.x, CAUSTIC_FADE_DEPTH_M.y, depth));
	weight *= smoothstep(0.0, 0.24, to_sun.y) * (1.0 - smoothstep(0.12, 0.40, pixel_m));
	if (weight <= 0.0) return vec2(1.0);
	float focus_m = depth * (1.0 - AIR_TO_WATER_IOR * to_sun.y / cosine) * caustic_strength;
	float filter_m = max(mix(OVERCAST_FILTER_M, CAUSTIC_FILTER_M, direct), pixel_m);
	float gain = focused_sun(entry, ripple_headings.zw, focus_m, filter_m);
	if (ripple_blend < 1.0) gain = mix(focused_sun(entry, ripple_headings.xy, focus_m, filter_m), gain, ripple_blend);
	return vec2(1.0) + (gain - 1.0) * weight * vec2(0.82 * direct, 0.52 * (1.0 - direct));
}
