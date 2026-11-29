uniform int sea_surface_mask = 0;
uniform vec4 sea_surface_patches[8]; // Four pairs of chart center/radius/intensity and authored parameters.
uniform float sea_surface_night = 0.0;

// Keep the mask and physical ring constants with SeaSurfaceModulation.cs.
const int SEA_SURFACE_SLICK = 1;
const int SEA_SURFACE_FOOTPRINT = 2;
const int SEA_SURFACE_LIGHT = 4;
const int SEA_SURFACE_PHYSICAL = SEA_SURFACE_SLICK | SEA_SURFACE_FOOTPRINT;
const float SEA_SURFACE_SLICK_CORE = 0.44;
const float SEA_SURFACE_FOOTPRINT_CORE = 0.62;
const float SEA_RING_EXPANSION_S = 10.0;
const vec2 SEA_RING_FADE_S = vec2(2.0, 12.0);
const vec2 SEA_RING_CENTER_FRACTION = vec2(0.28, 0.94);
const float SEA_RING_WIDTH_FRACTION = 0.14;
const float SEA_RING_HEIGHT_M = 0.036;
const float SEA_RING_HEIGHT_TO_HALF_WIDTH = 0.08;
const vec2 SEA_RING_GRID_SPAN_M = vec2(0.9, 3.2);
const float SEA_SLICK_WIND_DAMP = 0.22;
const float SEA_FOOTPRINT_CHOP_DAMP = 0.46;
const float SEA_FOOTPRINT_RIPPLE_DAMP = 0.92;

struct SeaSurfaceWaves {
	vec3 slick;
	vec3 footprint;
};

vec2 sea_surface_coast_slope(vec2 chart_slope) {
	return vec2(dot(hill_chart_axes.xz, chart_slope), dot(hill_chart_axes.yw, chart_slope));
}

vec3 sea_surface_radial_gain(vec4 patch, vec2 chart, float core) {
	if (patch.w <= 0.0) return vec3(0.0);
	vec2 delta = (chart - patch.xy) / patch.z;
	float distance_squared = dot(delta, delta);
	if (distance_squared >= 1.0) return vec3(0.0);
	if (distance_squared <= core * core) return vec3(patch.w, 0.0, 0.0);
	float distance = sqrt(distance_squared);
	float t = (distance - core) / (1.0 - core);
	float slope = -6.0 * patch.w * t * (1.0 - t) / (patch.z * (1.0 - core));
	return vec3(patch.w * (1.0 - t * t * (3.0 - 2.0 * t)), delta * (slope / distance));
}

SeaSurfaceWaves sea_surface_waves(vec2 coast_xz) {
	SeaSurfaceWaves waves = SeaSurfaceWaves(vec3(0.0), vec3(0.0));
	vec2 chart = ocean_hill_chart_position(coast_xz);
	if ((sea_surface_mask & SEA_SURFACE_SLICK) != 0) {
		vec3 a = sea_surface_radial_gain(sea_surface_patches[0], chart, SEA_SURFACE_SLICK_CORE);
		vec3 b = sea_surface_radial_gain(sea_surface_patches[2], chart, SEA_SURFACE_SLICK_CORE);
		waves.slick = vec3(1.0 - (1.0 - a.x) * (1.0 - b.x),
				sea_surface_coast_slope(a.yz * (1.0 - b.x) + b.yz * (1.0 - a.x)));
	}
	if ((sea_surface_mask & SEA_SURFACE_FOOTPRINT) != 0) {
		waves.footprint = sea_surface_radial_gain(sea_surface_patches[4], chart, SEA_SURFACE_FOOTPRINT_CORE);
		waves.footprint.yz = sea_surface_coast_slope(waves.footprint.yz);
	}
	return waves;
}

vec3 sea_surface_spectral_gain(SeaSurfaceWaves waves, float slick_weight, float footprint_weight) {
	float slick = 1.0 - slick_weight * waves.slick.x;
	float footprint = 1.0 - footprint_weight * waves.footprint.x;
	return vec3(slick * footprint, -(slick_weight * footprint) * waves.slick.yz
			- (footprint_weight * slick) * waves.footprint.yz);
}

mat3 sea_surface_wind_gains(SeaSurfaceWaves waves) {
	return mat3(sea_surface_spectral_gain(waves, SEA_SLICK_WIND_DAMP, 0.0),
			sea_surface_spectral_gain(waves, 1.0, SEA_FOOTPRINT_CHOP_DAMP),
			sea_surface_spectral_gain(waves, 1.0, SEA_FOOTPRINT_RIPPLE_DAMP));
}

float sea_surface_capillary_gain(SeaSurfaceWaves waves) {
	return (1.0 - waves.slick.x) * (1.0 - waves.footprint.x);
}

vec3 sea_surface_ring(vec2 coast_xz, float span) {
	if ((sea_surface_mask & SEA_SURFACE_FOOTPRINT) == 0 || span >= SEA_RING_GRID_SPAN_M.y) return vec3(0.0);
	float age = sea_surface_patches[5].x;
	if (age >= SEA_RING_FADE_S.y) return vec3(0.0);
	vec4 patch = sea_surface_patches[4];
	vec2 delta = ocean_hill_chart_position(coast_xz) - patch.xy;
	float radius = patch.z * mix(SEA_RING_CENTER_FRACTION.x, SEA_RING_CENTER_FRACTION.y, min(1.0, age / SEA_RING_EXPANSION_S));
	float width = patch.z * SEA_RING_WIDTH_FRACTION;
	float distance_squared = dot(delta, delta);
	if (distance_squared <= (radius - width) * (radius - width) || distance_squared >= (radius + width) * (radius + width))
		return vec3(0.0);
	float distance = sqrt(distance_squared);
	float offset = (distance - radius) / width;
	float envelope = 1.0 - offset * offset;
	float amplitude = min(SEA_RING_HEIGHT_M, SEA_RING_HEIGHT_TO_HALF_WIDTH * width) * patch.w
			* (1.0 - smoothstep(SEA_RING_FADE_S.x, SEA_RING_FADE_S.y, age))
			* (1.0 - smoothstep(SEA_RING_GRID_SPAN_M.x, SEA_RING_GRID_SPAN_M.y, span));
	float phase = PI * offset;
	float crest = cos(phase);
	float slope = -amplitude * (PI * sin(phase) * envelope + 4.0 * offset * crest) * envelope / width;
	return vec3(amplitude * envelope * envelope * crest, sea_surface_coast_slope(delta * (slope / distance)));
}

vec3 sea_surface_bioluminescence(vec2 coast_xz, float foam, vec2 wake) {
	if ((sea_surface_mask & SEA_SURFACE_LIGHT) == 0 || sea_surface_night <= 0.0) return vec3(0.0);
	float agitation = max(smoothstep(0.015, 0.30, foam), 0.52 * smoothstep(0.017, 0.32, max(wake.x, wake.y * 0.55)));
	if (agitation <= 0.0) return vec3(0.0);
	vec4 patch = sea_surface_patches[6];
	vec4 parameters = sea_surface_patches[7];
	vec2 delta = ocean_hill_chart_position(coast_xz) - patch.xy;
	vec2 along = parameters.zw;
	vec2 ellipse = vec2(dot(delta, along) / patch.z, dot(delta, vec2(-along.y, along.x)) / parameters.x);
	float taper = 1.0 - smoothstep(0.50, 1.0, dot(ellipse, ellipse));
	return vec3(0.035, 0.86, 0.51) * (sea_surface_night * patch.w * taper * agitation);
}
