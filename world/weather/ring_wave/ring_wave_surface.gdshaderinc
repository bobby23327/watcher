// CPU mirror: Watcher.Domain.Voyage.RingWaveField. Slot strength includes the published radial amplitude decay.
const int RING_WAVE_MAX_SLOTS = 3;
const int RING_WAVE_SLOT_VECTORS = 4;
const float RING_WAVE_TAU = 6.28318530718;
const float RING_WAVE_CENTER_FADE_START = 1.0;
const float RING_WAVE_CENTER_FADE_END = 6.0;
const float RING_WAVE_IMPACT_RADIUS = 28.0;
const float RING_WAVE_CRATER_RADIUS = 14.0;
const float RING_WAVE_REBOUND_HEIGHT = 3.5;
const float RING_WAVE_REBOUND_PEAK_NORMALIZATION = 6.75;
const float RING_WAVE_MAX_MEANDER = 10.0;
const float RING_WAVE_MEANDER_THICKNESS = 0.28;
const float RING_WAVE_LOBE_AMPLITUDE = 0.32;
const float RING_WAVE_TROUGH_CENTER = 0.78;
const float RING_WAVE_TROUGH_HALF_WIDTH = 0.50;
const float RING_WAVE_TAIL_CENTER = -1.65;
const float RING_WAVE_TAIL_HALF_WIDTH = 0.50;
const float RING_WAVE_TAIL_HEIGHT_RATIO = 0.28;
const float RING_WAVE_FRONT_SUPPORT = RING_WAVE_TROUGH_CENTER + RING_WAVE_TROUGH_HALF_WIDTH;
const float RING_WAVE_BACK_SUPPORT = RING_WAVE_TAIL_CENTER - RING_WAVE_TAIL_HALF_WIDTH;

uniform int ring_wave_count = 0;
uniform vec4 ring_wave_bounds = vec4(0.0);
// Center/radius/thickness, profile, motion, appearance. Four vectors per slot.
uniform vec4 ring_wave_slots[12];
uniform float ring_wave_vertical_bound = 0.0;
uniform float ring_wave_boost_bound = 0.0;
uniform vec4 ring_wave_optical = vec4(1.0); // Foam, crest light, impact foam, spray contribution to entrained air.

bool ring_wave_chart_in_bounds(vec2 chart) {
	return all(greaterThanEqual(chart, ring_wave_bounds.xy)) && all(lessThanEqual(chart, ring_wave_bounds.zw));
}

float ring_wave_max_meander(float half_thickness) {
	return min(RING_WAVE_MAX_MEANDER, half_thickness * RING_WAVE_MEANDER_THICKNESS);
}

vec2 ring_wave_center_fade(float radius) {
	const float WIDTH = RING_WAVE_CENTER_FADE_END - RING_WAVE_CENTER_FADE_START;
	float t = clamp((radius - RING_WAVE_CENTER_FADE_START) / WIDTH, 0.0, 1.0);
	return vec2(t * t * (3.0 - 2.0 * t), 6.0 * t * (1.0 - t) / WIDTH);
}

vec4 ring_wave_shape(vec2 dir, vec4 center, vec4 motion, float span) {
	float seed_phase = RING_WAVE_TAU * motion.z;
	vec2 phase = vec2(seed_phase + 0.42 * motion.y, 1.71 * seed_phase - 0.68 * motion.y);
	vec2 phase_sin = sin(phase);
	vec2 phase_cos = cos(phase);
	vec2 dir2 = vec2(dir.x * dir.x - dir.y * dir.y, 2.0 * dir.x * dir.y);
	vec2 dir3 = vec2(dir2.x * dir.x - dir2.y * dir.y, dir2.y * dir.x + dir2.x * dir.y);
	float angular_span = span / max(center.z, RING_WAVE_CENTER_FADE_END);
	float band = 1.0 - smoothstep(0.30, 1.10, span / center.w);
	float filter2 = band * (1.0 - smoothstep(0.42, 1.05, angular_span));
	float filter3 = band * (1.0 - smoothstep(0.28, 0.70, angular_span));
	vec2 harmonic2 = filter2 * vec2(dir2.x * phase_cos.x - dir2.y * phase_sin.x, dir2.y * phase_cos.x + dir2.x * phase_sin.x);
	vec2 harmonic3 = filter3 * vec2(dir3.x * phase_cos.y - dir3.y * phase_sin.y, dir3.y * phase_cos.y + dir3.x * phase_sin.y);
	float meander = ring_wave_max_meander(center.w);
	return vec4(meander * (0.67 * harmonic2.x + 0.33 * harmonic3.y), meander * (-1.34 * harmonic2.y + 0.99 * harmonic3.x),
			1.0 + RING_WAVE_LOBE_AMPLITUDE * (0.57 * harmonic2.y + 0.43 * harmonic3.x),
			RING_WAVE_LOBE_AMPLITUDE * (1.14 * harmonic2.x - 1.29 * harmonic3.y));
}

bool ring_wave_point(vec2 delta, float radius, vec4 center, vec4 motion, float span, out vec2 dir, out float u, out vec4 shape) {
	float max_meander = ring_wave_max_meander(center.w);
	float radial_offset = radius - center.z;
	if (radius <= RING_WAVE_CENTER_FADE_START || radial_offset <= RING_WAVE_BACK_SUPPORT * center.w - max_meander
			|| radial_offset >= RING_WAVE_FRONT_SUPPORT * center.w + max_meander) return false;
	dir = delta / radius;
	shape = ring_wave_shape(dir, center, motion, span);
	u = (radial_offset - shape.x) / center.w;
	return u > RING_WAVE_BACK_SUPPORT && u < RING_WAVE_FRONT_SUPPORT;
}

vec2 ring_wave_bell(float u, float center, float width) {
	float x = (u - center) / width;
	float edge = max(0.0, 1.0 - x * x);
	float square = edge * edge;
	return vec2(square * edge, -6.0 * x * square / width);
}

vec2 ring_wave_crest(float u, float steepness, float half_thickness, float span) {
	float footprint = smoothstep(0.12, 0.80, span / half_thickness);
	float front_width = 0.62 - 0.22 * steepness + 0.12 * footprint;
	float back_width = 1.38 + 0.13 * steepness + 0.10 * footprint;
	return ring_wave_bell(u, 0.0, mix(back_width, front_width, step(0.0, u)));
}

vec3 ring_wave_impact(vec2 delta, float radius_squared, vec4 profile, float strength) {
	const float IMPACT_RADIUS_SQUARED = RING_WAVE_IMPACT_RADIUS * RING_WAVE_IMPACT_RADIUS;
	const float CRATER_RADIUS_SQUARED = RING_WAVE_CRATER_RADIUS * RING_WAVE_CRATER_RADIUS;
	if (radius_squared >= IMPACT_RADIUS_SQUARED || (profile.z <= 0.0 && profile.w <= 0.0)) return vec3(0.0);
	float q = radius_squared / IMPACT_RADIUS_SQUARED;
	float rim = 1.0 - q;
	float crater = max(0.0, 1.0 - radius_squared / CRATER_RADIUS_SQUARED);
	float rebound = RING_WAVE_REBOUND_HEIGHT * RING_WAVE_REBOUND_PEAK_NORMALIZATION * profile.z;
	float height = strength * (rebound * q * rim * rim - profile.w * crater * crater * crater);
	float derivative = rebound * rim * (1.0 - 3.0 * q) / IMPACT_RADIUS_SQUARED
			+ 3.0 * profile.w * crater * crater / CRATER_RADIUS_SQUARED;
	float slope = 2.0 * strength * derivative;
	return vec3(height, slope * delta);
}

vec4 ring_wave_surface_at(vec2 chart, float span, vec4 center, vec4 profile, vec4 motion, float boost) {
	vec2 delta = chart - center.xy;
	float radius_squared = dot(delta, delta);
	vec3 impact = ring_wave_impact(delta, radius_squared, profile, motion.x);
	if (profile.x <= 0.0 && profile.y <= 0.0) return vec4(impact, 1.0);
	float radius = sqrt(radius_squared);
	vec2 dir;
	float u;
	vec4 shape;
	if (!ring_wave_point(delta, radius, center, motion, span, dir, u, shape)) return vec4(impact, 1.0);

	vec2 crest = ring_wave_crest(u, motion.w, center.w, span);
	vec2 tail = ring_wave_bell(u, RING_WAVE_TAIL_CENTER, RING_WAVE_TAIL_HALF_WIDTH);
	vec2 trough = ring_wave_bell(u, RING_WAVE_TROUGH_CENTER, RING_WAVE_TROUGH_HALF_WIDTH);
	vec2 crests = crest + RING_WAVE_TAIL_HEIGHT_RATIO * tail;
	float height = profile.x * shape.z * crests.x - profile.y * trough.x;
	float profile_slope = (profile.x * shape.z * crests.y - profile.y * trough.y) / center.w;
	vec2 fade = ring_wave_center_fade(radius);
	float gain = motion.x * fade.x;
	float radial = gain * profile_slope + motion.x * fade.y * height;
	float tangential = gain * (profile.x * shape.w * crests.x - profile_slope * shape.y) / radius;
	float crest_factor = profile.x > 0.0 ? min(1.0, gain * crest.x * shape.z) : 0.0;
	float boost_filter = 1.0 - smoothstep(0.25, 0.75, span / center.w);
	vec2 gradient = radial * dir + tangential * vec2(-dir.y, dir.x);
	return vec4(vec3(gain * height, gradient) + impact, 1.0 + boost * crest_factor * boost_filter);
}

void add_ring_wave_surface(vec2 coast_xz, float span, inout vec4 waves) {
	if (ring_wave_count <= 0) return;
	vec2 chart = ocean_hill_chart_position(coast_xz);
	if (!ring_wave_chart_in_bounds(chart)) return;
	vec3 surface = vec3(0.0);
	float gain = 1.0;
	int count = min(ring_wave_count, RING_WAVE_MAX_SLOTS);
	for (int i = 0; i < count; i++) {
		int base = i * RING_WAVE_SLOT_VECTORS;
		vec4 motion = ring_wave_slots[base + 2];
		if (motion.x <= 0.0) continue;
		vec4 local = ring_wave_surface_at(chart, span, ring_wave_slots[base], ring_wave_slots[base + 1],
				motion, ring_wave_slots[base + 3].z);
		surface += local.xyz;
		gain = max(gain, local.w);
	}
	waves.xyz += vec3(surface.x, sea_surface_coast_slope(surface.yz));
	waves.w *= gain;
}
