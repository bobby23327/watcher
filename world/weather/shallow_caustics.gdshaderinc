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

vec3 shelf_receiver(vec3 bed, bool sunlight, bool afterwash) {
	if (!sunlight && !afterwash) return vec3(0.0);
	float mean_depth = offshore_height(bed.xz) - bed.y;
	// Outside wave reach the whole triangle remains dry or below the optical cutoff.
	const float CREST_MARGIN_M = 8.0;
	float max_depth = CREST_MARGIN_M + (sunlight ? CAUSTIC_FADE_DEPTH_M.y : 0.0);
	if (mean_depth < -CREST_MARGIN_M || mean_depth > max_depth)
		return vec3(bed.xz, mean_depth);
	// The shelf needs just the orbital offset and elevation. Evaluate these at its vertices.
	vec3 orbit;
	vec2 gradient;
	mat2 mapping;
	sample_swell_orbits_at(bed.xz, 0.0, wave_clock, orbit, gradient, mapping);
	vec2 parcel = bed.xz - orbit.xz;
	float still_depth = mean_depth + particle_wave_surface(bed.xz, wave_clock).x;
	float depth = still_depth + orbit.y;
	// At the moving shoreline, evaluate elevation at the parcel that actually displaced onto this vertex.
	float correction = 1.0 - smoothstep(1.0, 2.0, abs(depth));
	if (correction > 0.0) {
		vec2 source = bed.xz - ocean_parcel_step(mapping, orbit.xz);
		sample_swell_orbits_at(source, 0.0, wave_clock, orbit, gradient, mapping);
		parcel = mix(parcel, source, correction);
		depth = mix(depth, still_depth + orbit.y, correction);
	}
	return vec3(parcel, depth);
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
