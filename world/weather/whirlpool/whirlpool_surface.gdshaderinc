// Shared analytical whirlpool surface funnel (CPU mirror: Watcher.Domain.Voyage.WhirlpoolField).
const int WHIRLPOOL_MAX_SLOTS = 8;
const float WHIRLPOOL_TIP_RADIUS_RATIO = 0.17;
const float WHIRLPOOL_MIN_TIP_RADIUS = 0.036;
const float WHIRLPOOL_MAX_EFFECTIVE_TIP = 0.34;
const float WHIRLPOOL_FUNNEL_POWER = 3.05;
const float WHIRLPOOL_RIM_START = 0.26;
const float WHIRLPOOL_RIM_SPAN = 0.74;
const float WHIRLPOOL_SPIRAL_TWIST_GAIN = 5.4;
const float WHIRLPOOL_SPIRAL_LOG_OFFSET = 0.14;
const float WHIRLPOOL_RIM_WAVE_MODULATION = 0.42;
const float WHIRLPOOL_WAVE_DAMP_INNER = 0.16;
const float WHIRLPOOL_WAVE_DAMP_OUTER = 0.90;

uniform int whirlpool_count = 0;
uniform vec4 whirlpool_bounds = vec4(1e9, 1e9, -1e9, -1e9);
uniform vec4 whirlpool_slots[32]; // 8 slots * 4 vec4s.
uniform float whirlpool_vertical_bound = 0.0;
uniform vec4 whirlpool_optical = vec4(1.0, 1.0, 1.0, 1.0); // foam, turquoise scatter, eye darkening, reserved.

struct WhirlpoolSurface {
	float height;
	vec2 gradient; // Coast-space XZ slope.
	float ambient_gain;
	vec2 ambient_gradient;
};

bool whirlpool_in_bounds(vec2 chart) {
	return whirlpool_count > 0
			&& chart.x >= whirlpool_bounds.x && chart.x <= whirlpool_bounds.z
			&& chart.y >= whirlpool_bounds.y && chart.y <= whirlpool_bounds.w;
}

float whirlpool_effective_tip(float core, float radius, float span) {
	float base_tip = max(WHIRLPOOL_MIN_TIP_RADIUS, core * WHIRLPOOL_TIP_RADIUS_RATIO);
	float span_tip = radius > 1e-4 ? (0.40 * span / radius) : base_tip;
	return clamp(max(base_tip, span_tip), WHIRLPOOL_MIN_TIP_RADIUS, WHIRLPOOL_MAX_EFFECTIVE_TIP);
}

vec2 whirlpool_bowl_eval(float rho, float tip, float amplitude) {
	if (amplitude <= 0.0) return vec2(0.0);
	float hypot = sqrt(rho * rho + tip * tip);
	float s_max = sqrt(1.0 + tip * tip) - tip;
	float u = clamp(1.0 - (hypot - tip) / s_max, 0.0, 1.0);
	float u_pm1 = pow(u, WHIRLPOOL_FUNNEL_POWER - 1.0);
	float bowl = u_pm1 * u;
	float d_bowl = -WHIRLPOOL_FUNNEL_POWER * u_pm1 * (rho / (s_max * hypot));
	return vec2(-amplitude * bowl, -amplitude * d_bowl);
}

WhirlpoolSurface sample_whirlpool_surface(vec2 coast_xz, float span) {
	WhirlpoolSurface result = WhirlpoolSurface(0.0, vec2(0.0), 1.0, vec2(0.0));
	if (whirlpool_count <= 0) return result;
	vec2 chart = ocean_hill_chart_position(coast_xz);
	if (!whirlpool_in_bounds(chart)) return result;

	vec2 chart_grad = vec2(0.0);
	int count = min(whirlpool_count, WHIRLPOOL_MAX_SLOTS);
	for (int i = 0; i < count; i++) {
		int base = i * 4;
		vec4 s0 = whirlpool_slots[base];
		vec4 s1 = whirlpool_slots[base + 1];
		float strength = s1.z;
		if (strength <= 0.0) continue;

		vec2 delta = chart - s0.xy;
		float radius = s0.z;
		if (dot(delta, delta) >= radius * radius) continue;

		vec4 s2 = whirlpool_slots[base + 2];
		vec4 s3 = whirlpool_slots[base + 3];
		float inv_radius = 1.0 / radius;
		vec2 axis_a = s2.xy;
		vec2 axis_b = vec2(-axis_a.y, axis_a.x);
		float inv_aspect = s2.z;
		vec2 ell = vec2(dot(delta, axis_a) * inv_radius, dot(delta, axis_b) * (inv_aspect * inv_radius));
		float rho_sq = dot(ell, ell);
		if (rho_sq >= 1.0) continue;

		float rho = sqrt(rho_sq);
		float core = s0.w;
		float core_m = radius * core;
		float bowl_filter = 1.0 - smoothstep(0.45 * core_m, 1.35 * core_m, span);
		float rim_filter = 1.0 - smoothstep(0.14 * radius, 0.42 * radius, span);
		float ridge_filter = 1.0 - smoothstep(0.06 * radius, 0.22 * radius, span);
		float tip = whirlpool_effective_tip(core, radius, span);

		vec2 bowl = whirlpool_bowl_eval(rho, tip, s1.x * strength * bowl_filter);
		float h = bowl.x;
		vec2 d_ell = rho > 1e-5 ? (bowl.y / rho) * ell : vec2(0.0);

		float rim_amp = s1.y * strength * rim_filter;
		if (rho > WHIRLPOOL_RIM_START && rim_amp > 0.0) {
			float tr = clamp((rho - WHIRLPOOL_RIM_START) / WHIRLPOOL_RIM_SPAN, 0.0, 1.0);
			float om = 1.0 - tr;
			float bell = 16.0 * tr * tr * om * om;
			float d_bell = 32.0 * tr * om * (1.0 - 2.0 * tr) / WHIRLPOOL_RIM_SPAN;
			float spin = s3.x < 0.0 ? -1.0 : 1.0;
			float arms = floor(s2.w);
			float theta = atan(ell.y, ell.x);
			float psi = arms * (theta - spin * s1.w) + spin * WHIRLPOOL_SPIRAL_TWIST_GAIN * log(rho + WHIRLPOOL_SPIRAL_LOG_OFFSET);
			float wave_gain = WHIRLPOOL_RIM_WAVE_MODULATION * ridge_filter;
			float wave = (1.0 - WHIRLPOOL_RIM_WAVE_MODULATION) + wave_gain * cos(psi);
			h += rim_amp * bell * wave;
			d_ell += (rim_amp * d_bell * wave / rho) * ell;
			if (wave_gain > 0.0) {
				float d_wave = -rim_amp * bell * wave_gain * sin(psi);
				float inv_rho_sq = 1.0 / max(rho_sq, 1e-5);
				vec2 d_psi = arms * vec2(-ell.y, ell.x) * inv_rho_sq
						+ (spin * WHIRLPOOL_SPIRAL_TWIST_GAIN / (rho * (rho + WHIRLPOOL_SPIRAL_LOG_OFFSET))) * ell;
				d_ell += d_wave * d_psi;
			}
		}

		result.height += h;
		chart_grad += (d_ell.x * axis_a + d_ell.y * inv_aspect * axis_b) * inv_radius;
		float damping = s3.w * strength;
		float damp_width = WHIRLPOOL_WAVE_DAMP_OUTER - WHIRLPOOL_WAVE_DAMP_INNER;
		float t = clamp((rho - WHIRLPOOL_WAVE_DAMP_INNER) / damp_width, 0.0, 1.0);
		float gain = 1.0 - damping * (1.0 - t * t * (3.0 - 2.0 * t));
		vec2 gain_gradient = vec2(0.0);
		if (t > 0.0 && t < 1.0) {
			float slope = 6.0 * damping * t * (1.0 - t) / damp_width;
			gain_gradient = (slope * inv_radius / rho) * (ell.x * axis_a + ell.y * inv_aspect * axis_b);
		}
		result.ambient_gradient = gain * result.ambient_gradient + result.ambient_gain * gain_gradient;
		result.ambient_gain *= gain;
	}
	result.gradient = sea_surface_coast_slope(chart_grad);
	result.ambient_gradient = sea_surface_coast_slope(result.ambient_gradient);
	return result;
}
