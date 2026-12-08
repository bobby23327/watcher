// Shared analytical rogue wave / cross-swell surface (CPU mirror: Watcher.Domain.Voyage.RogueWaveField).
// Branchless helpers keep DXC IR compact across Ocean's vertex morph & fragment callsites.
const int ROGUE_WAVE_MAX_SLOTS = 2;
const float RW_MAX_SUPPORT_U = 2.40;
const float RW_WINDOW_START_U = 1.45;
const float RW_MAX_MEANDER_M = 9.5;
const float RW_MEANDER_THICKNESS_RATIO = 0.34;
const float RW_CREST_DECAY_RATE = 2.25;
const float RW_TROUGH_CENTER_U = 0.78;
const float RW_TROUGH_WIDTH_U = 0.54;
const float RW_CHOP_AMP_FRACTION = 0.22;
const float RW_CHOP_RIDGE_SOFTNESS = 0.045;
const float RW_TAU = 6.28318530718;

uniform int rogue_wave_count = 0;
uniform vec4 rogue_wave_bounds = vec4(1e9, 1e9, -1e9, -1e9);
uniform vec4 rogue_wave_slots[8]; // 2 slots * 4 vec4s.
uniform float rogue_wave_vertical_bound = 0.0;
uniform vec4 rogue_wave_optical = vec4(1.0, 0.9, 1.0, 1.0); // foam, crest glow, chop scale, reserved.

struct RogueWaveSurface {
	float height;
	vec2 gradient; // Coast-space XZ slope.
	float ambient_gain;
	float crest_factor;
};

bool rogue_wave_in_bounds(vec2 chart) {
	return rogue_wave_count > 0
			&& chart.x >= rogue_wave_bounds.x && chart.x <= rogue_wave_bounds.z
			&& chart.y >= rogue_wave_bounds.y && chart.y <= rogue_wave_bounds.w;
}

float rw_smoothstep_deriv(float e0, float e1, float x) {
	float t = clamp((x - e0) / (e1 - e0), 0.0, 1.0);
	return 6.0 * t * (1.0 - t) / (e1 - e0);
}

vec2 rw_meander(float t, float half_thickness, float phase, float seed_tau, float span) {
	float filt = 1.0 - smoothstep(0.18 * half_thickness, 0.58 * half_thickness, span);
	float amp = min(half_thickness * RW_MEANDER_THICKNESS_RATIO, RW_MAX_MEANDER_M) * filt;
	float a1 = t * 0.035 + seed_tau * 1.13;
	float a2 = t * 0.089 - phase * 0.52 + seed_tau * 2.41;
	float val = amp * (0.64 * sin(a1) + 0.36 * sin(a2));
	float deriv = amp * (0.64 * 0.035 * cos(a1) + 0.36 * 0.089 * cos(a2));
	return vec2(val, deriv);
}

vec2 rw_lobe(float t, float half_thickness, float phase, float seed_tau, float span) {
	float filt = 1.0 - smoothstep(0.14 * half_thickness, 0.48 * half_thickness, span);
	float gain = 0.40 * filt;
	float b1 = t * 0.048 + phase * 0.42 + seed_tau * 1.91;
	float b2 = t * 0.123 - phase * 0.86 + seed_tau * 0.67;
	float val = 1.0 + gain * (0.58 * sin(b1) + 0.42 * cos(b2));
	float deriv = gain * (0.58 * 0.048 * cos(b1) - 0.42 * 0.123 * sin(b2));
	return vec2(val, deriv);
}

vec2 rw_crest_eval(float u, float steepness, float half_thickness, float span) {
	float asym = 0.42 + 0.56 * steepness;
	float denom = sqrt(u * u + 0.14);
	float sig = 0.5 + 0.5 * (u / denom);
	float d_sig = 0.5 * 0.14 / (denom * denom * denom);

	float k = (1.12 - 0.38 * asym) + 1.12 * asym * sig;
	float z = u * k;
	float dz_du = k + u * (1.12 * asym) * d_sig;

	float base_tip = 0.055 + 0.045 * (1.0 - steepness);
	float tip = clamp(max(base_tip, 0.52 * span / half_thickness), 0.04, 0.45);
	float hyp = sqrt(z * z + tip * tip);
	float r = hyp - tip;
	float crest = exp(-RW_CREST_DECAY_RATE * r);
	float d_crest = (-RW_CREST_DECAY_RATE * crest * (z / hyp)) * dz_du;
	return vec2(crest, d_crest);
}

vec2 rw_trough_eval(float u) {
	float gate = smoothstep(0.06, 0.46, u);
	float d_gate = rw_smoothstep_deriv(0.06, 0.46, u);
	float u_t = (u - RW_TROUGH_CENTER_U) / RW_TROUGH_WIDTH_U;
	float bell = exp(-u_t * u_t);
	float d_bell = bell * (-2.0 * u_t / RW_TROUGH_WIDTH_U);
	return vec2(gate * bell, d_gate * bell + gate * d_bell);
}

vec2 rw_sharp_ridge(float p) {
	float sp = sin(p);
	float cp = cos(p);
	float rad = sqrt(sp * sp + RW_CHOP_RIDGE_SOFTNESS);
	return vec2((1.0 - rad) * 1.48 - 0.52, -1.48 * (sp * cp / rad));
}

RogueWaveSurface sample_rogue_wave_surface(vec2 coast_xz, float span) {
	RogueWaveSurface result = RogueWaveSurface(0.0, vec2(0.0), 1.0, 0.0);
	if (rogue_wave_count <= 0) return result;
	vec2 chart = ocean_hill_chart_position(coast_xz);
	if (!rogue_wave_in_bounds(chart)) return result;

	vec2 chart_grad = vec2(0.0);
	float chop_filt = 1.0 - smoothstep(0.9, 4.2, span);
	int count = min(rogue_wave_count, ROGUE_WAVE_MAX_SLOTS);
	for (int i = 0; i < count; i++) {
		int base = i * 4;
		vec4 s0 = rogue_wave_slots[base];
		vec4 s1 = rogue_wave_slots[base + 1];
		vec4 s2 = rogue_wave_slots[base + 2];
		float strength = s2.x;
		float wave_h = s1.z;
		if (strength <= 0.0 || wave_h <= 0.0) continue;

		vec2 delta = chart - s0.xy;
		vec2 dir = s0.zw;
		float s = dot(delta, dir);
		float t = -delta.x * dir.y + delta.y * dir.x;

		float half_len = s1.x;
		float tn = t / half_len;
		float half_thick = s1.y;
		if (abs(tn) >= 1.0 || abs(s) >= half_thick * RW_MAX_SUPPORT_U + RW_MAX_MEANDER_M) continue;

		float phase = s2.y;
		float seed_tau = s2.z * RW_TAU;
		vec2 meander = rw_meander(t, half_thick, phase, seed_tau, span);
		float s_eff = s - meander.x;
		float inv_l = 1.0 / half_thick;
		float u = s_eff * inv_l;
		float abs_u = abs(u);
		if (abs_u >= RW_MAX_SUPPORT_U) continue;

		vec4 s3 = rogue_wave_slots[base + 3];
		float w = 1.0 - tn * tn;
		float env_t = w * w;
		float d_env_t = -4.0 * tn * w / half_len;

		float win_u = 1.0 - smoothstep(RW_WINDOW_START_U, RW_MAX_SUPPORT_U, abs_u);
		float d_win_u = -rw_smoothstep_deriv(RW_WINDOW_START_U, RW_MAX_SUPPORT_U, abs_u) * (u >= 0.0 ? 1.0 : -1.0);

		vec2 lobe = rw_lobe(t, half_thick, phase, seed_tau, span);
		vec2 crest = rw_crest_eval(u, s2.w, half_thick, span);
		vec2 trough = rw_trough_eval(u);

		float u_c = (u - 0.08) / 0.62;
		float chop_env = exp(-u_c * u_c) * chop_filt;
		float d_chop_env_du = chop_env * (-2.0 * u_c / 0.62);
		vec2 r = rw_sharp_ridge(s_eff * 0.24 + t * 0.11 + (lobe.x - 1.0) * 2.4 - phase * 1.65 + seed_tau * 1.3);
		float chop_sum = r.x;
		float d_chop_ds = r.y * 0.24;
		float d_chop_dt_raw = r.y * (0.11 + 2.4 * lobe.y);

		float chop_amp = wave_h * RW_CHOP_AMP_FRACTION * s3.z;
		float main_h = wave_h * lobe.x * crest.x - s1.w * trough.x + chop_amp * chop_env * chop_sum;
		float scale = strength * env_t * win_u;
		float h = scale * main_h;

		float d_prof_du = wave_h * lobe.x * crest.y - s1.w * trough.y + chop_amp * d_chop_env_du * chop_sum;
		float d_main_ds = d_prof_du * inv_l + chop_amp * chop_env * d_chop_ds;
		float d_chop_dt = d_chop_dt_raw - d_chop_ds * meander.y;
		float d_main_dt = wave_h * lobe.y * crest.x - d_prof_du * (meander.y * inv_l) + chop_amp * chop_env * d_chop_dt;

		float d_scale_ds = strength * env_t * (d_win_u * inv_l);
		float d_scale_dt = strength * (d_env_t * win_u - env_t * d_win_u * (meander.y * inv_l));

		float d_h_ds = d_scale_ds * main_h + scale * d_main_ds;
		float d_h_dt = d_scale_dt * main_h + scale * d_main_dt;
		chart_grad += vec2(d_h_ds * dir.x - d_h_dt * dir.y, d_h_ds * dir.y + d_h_dt * dir.x);

		result.height += h;
		float cf = clamp(scale * crest.x * lobe.x, 0.0, 1.35);
		float boost_filter = 1.0 - smoothstep(0.25 * half_thick, 0.75 * half_thick, span);
		result.ambient_gain = max(result.ambient_gain, 1.0 + s3.w * min(1.0, cf) * boost_filter);
		result.crest_factor = max(result.crest_factor, min(1.0, cf));
	}
	result.gradient = sea_surface_coast_slope(chart_grad);
	return result;
}
