#ifndef WATCHER_AURORA_CURTAIN
#define WATCHER_AURORA_CURTAIN

// x=effective intensity [0..1.5], y=substorm [0..1], z=aurora_clock (seconds), w=oval_shift [-1..1]
uniform vec4 aurora_params = vec4(0.0);
// Linear RGB low-frequency aurora ambient color for clouds, sea volume scatter & SSS.
uniform vec3 aurora_ambient = vec3(0.0);

const float AURORA_EARTH_RADIUS_KM = 6371.0;
const float AURORA_BASE_ALTITUDE_KM = 84.0;
const float AURORA_TOP_ALTITUDE_KM = 490.0;
const float AURORA_MIN_RAY_Y = 0.014;
const float AURORA_HORIZON_FADE_END_Y = 0.11;
const float AURORA_EXTINCTION_PER_KM = 0.00054;
const float AURORA_FIELD_DIP_SLOPE = 0.21;
const float AURORA_WORLD_TO_CURTAIN = 0.0022;
const float AURORA_ALT_QUAD_BIAS = 0.15;
const float AURORA_CORE_INV_SIGMA = 1.5491933; // sqrt(2.4) crisp-painterly silk ribbon focus
const float AURORA_PIXEL_RAD = 0.0018;
const float AURORA_HEM_MAX_DIP = 0.075;
const float AURORA_TOP_MAX_RISE = 0.175;
const float AURORA_RIBBON_Y_BOUND = 0.56;
const float AURORA_MAX_D_ENVELOPE = 2.50;

// Compact 6-float knot keeps compute shader register pressure low and GPU warp occupancy high.
struct AuroraKnot {
	vec2 w_low;
	vec2 w_alt;
	float h_alt;
	float dist;
};

vec3 aurora_mod289(vec3 x) {
	return x - floor(x * (1.0 / 289.0)) * 289.0;
}

vec2 aurora_mod289(vec2 x) {
	return x - floor(x * (1.0 / 289.0)) * 289.0;
}

vec3 aurora_permute(vec3 x) {
	return aurora_mod289(((x * 34.0) + 1.0) * x);
}

// Smooth isotropic 2D simplex noise in [-1, 1] for 2D macro curtain warps.
float aurora_snoise(vec2 v) {
	const vec4 C = vec4(0.211324865405187, 0.366025403784439, -0.577350269189626, 0.024390243902439);
	vec2 i = floor(v + dot(v, C.yy));
	vec2 x0 = v - i + dot(i, C.xx);
	vec2 i1 = (x0.x > x0.y) ? vec2(1.0, 0.0) : vec2(0.0, 1.0);
	vec4 x12 = x0.xyxy + C.xxzz;
	x12.xy -= i1;
	i = aurora_mod289(i);
	vec3 p = aurora_permute(aurora_permute(i.y + vec3(0.0, i1.y, 1.0)) + i.x + vec3(0.0, i1.x, 1.0));
	vec3 m = max(0.5 - vec3(dot(x0, x0), dot(x12.xy, x12.xy), dot(x12.zw, x12.zw)), 0.0);
	m = m * m;
	m = m * m;
	vec3 x = 2.0 * fract(p * C.www) - 1.0;
	vec3 h = abs(x) - 0.5;
	vec3 a0 = x - floor(x + 0.5);
	m *= 1.79284291400159 - 0.85373472095314 * (a0 * a0 + h * h);
	vec3 g;
	g.x = a0.x * x0.x + h.x * x0.y;
	g.yz = a0.yz * x12.xz + h.yz * x12.yw;
	return 130.0 * dot(m, g);
}

// Unclamped C2-smooth 1D+time value noise in [-1, 1] with zero clamp corners (~3.5x cheaper than 2D simplex).
float aurora_c2_noise(float s, float ty) {
	float ix = floor(s);
	float fx = s - ix;
	float iy = floor(ty);
	float fy = ty - iy;
	float ux = fx * fx * fx * (fx * (fx * 6.0 - 15.0) + 10.0);
	float uy = fy * fy * (3.0 - 2.0 * fy);
	vec4 px = fract(vec4(ix, ix + 1.0, ix, ix + 1.0) * 0.1031);
	vec4 py = fract(vec4(iy, iy, iy + 1.0, iy + 1.0) * 0.11369);
	vec4 p = px + py * 19.19;
	p = fract((p + 33.33) * (px + py + p));
	return mix(mix(p.x, p.y, ux), mix(p.z, p.w, ux), uy) * 2.0 - 1.0;
}

// RMS-matched fast filament noise for high-contrast vertical plumes.
float aurora_fnoise(float s, float ty) {
	return clamp(aurora_c2_noise(s, ty) * 1.45, -1.0, 1.0);
}

// Analytical intersection with an atmospheric spherical shell at altitude h_km above Earth.
float aurora_shell_distance_km(float dy, float h_km) {
	float b = AURORA_EARTH_RADIUS_KM * dy;
	return -b + sqrt(b * b + h_km * h_km + 2.0 * AURORA_EARTH_RADIUS_KM * h_km);
}

// Abramowitz & Stegun 7.1.26 polynomial factor: erfc(a) = aurora_erfc_poly(a) * exp(-a * a) for a >= 0.
float aurora_erfc_poly(float a) {
	float t = 1.0 / (1.0 + 0.3275911 * a);
	return ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t;
}

// Cancellation-free erf(max(x0, x1)) - erf(min(x0, x1)), reusing endpoint exponentials e0 and e1.
float aurora_erf_span(float x0, float x1, float e0, float e1) {
	float lo = min(x0, x1);
	float hi = max(x0, x1);
	float e_lo = (x0 <= x1) ? e0 : e1;
	float e_hi = (x0 <= x1) ? e1 : e0;
	if (lo >= 0.0) { return aurora_erfc_poly(lo) * e_lo - aurora_erfc_poly(hi) * e_hi; }
	if (hi <= 0.0) { return aurora_erfc_poly(-hi) * e_hi - aurora_erfc_poly(-lo) * e_lo; }
	return 2.0 - aurora_erfc_poly(-lo) * e_lo - aurora_erfc_poly(hi) * e_hi;
}

// Exact analytical segment average of exp(-x^2) for linear x in [x0, x1], plus Gaussian-weighted centroid u in [0, 1].
// Eliminates grazing-angle thin-sheet undersampling noise even when horizontal step size exceeds curtain thickness.
float aurora_gaussian_segment(float x0, float x1, out float u_mean) {
	const float HALF_SQRT_PI = 0.886226925;
	const float SQRT_PI = 1.77245385;
	float dx = x1 - x0;
	float adx = abs(dx);
	if (adx < 0.04) {
		float xm = 0.5 * (x0 + x1);
		u_mean = clamp(0.5 - (xm * dx) * (1.0 / 6.0), 0.0, 1.0);
		return exp(-xm * xm);
	}
	float e0 = exp(-x0 * x0);
	float e1 = exp(-x1 * x1);
	float span = max(0.0, aurora_erf_span(x0, x1, e0, e1));
	if (span > 1e-6) {
		float signed_span = (dx >= 0.0) ? span : -span;
		float x_mean = (e0 - e1) / (SQRT_PI * signed_span);
		u_mean = clamp((x_mean - x0) / dx, 0.0, 1.0);
	} else {
		u_mean = (abs(x0) <= abs(x1)) ? 0.0 : 1.0;
	}
	return HALF_SQRT_PI * span / adx;
}

float aurora_alt_curve(float s) {
	return mix(s, s * s, AURORA_ALT_QUAD_BIAS);
}

// Feathered painterly vertical plumes with travelling solar-wind energy surges.
// Highest canopy deck (tier >= 0.95) naturally omits the finest E-region silk octave for airy upper-atmosphere softness.
float aurora_plume_filaments(float s, float seed, float tier, float t, float fine_fade, float substorm, float filter_s,
		out float bundle_mask, out float surge_pulse, out float ray_reach, out float zone_noise) {
	float f_bundle = aurora_fnoise(s * 2.4 - t * 0.28 + seed * 5.3, t * 0.18 + seed * 2.1);
	float f_surge = aurora_fnoise(s * 1.25 - t * 0.92 + seed * 3.7, t * 0.32 - seed * 1.9);
	float f_plume = aurora_fnoise(s * 11.0 + t * 0.76 + seed * 11.7, t * 0.44 - seed * 4.9);
	bundle_mask = mix(mix(0.18, 0.26, substorm), 1.18,
			smoothstep(mix(-0.24, -0.58, substorm), mix(0.56, 0.28, substorm), f_bundle));
	surge_pulse = smoothstep(0.18, 0.84, 0.5 + 0.5 * f_surge) * mix(0.45, 1.0, substorm);
	float plume_bar = smoothstep(mix(-0.22, -0.44, substorm), mix(0.54, 0.34, substorm), f_plume);
	float w_plume = 1.0 - smoothstep(0.65, 1.55, filter_s * 11.0);
	float plume_term = mix(0.84, mix(0.20, 1.44, plume_bar), w_plume);
	float w_wisp = (1.0 - smoothstep(0.50, 1.25, filter_s * 26.0)) * smoothstep(0.04, 0.32, fine_fade);
	float wisp_bar = 0.5;
	float wisp_term = 1.0;
	if (w_wisp > 0.01) {
		float f_wisp = aurora_fnoise(s * 26.0 - t * 1.38 - seed * 17.3, t * 0.78 + seed * 8.3);
		wisp_bar = smoothstep(mix(-0.20, -0.40, substorm), mix(0.56, 0.38, substorm), f_wisp);
		wisp_term = mix(1.0, mix(0.32, 1.38, wisp_bar), w_wisp);
	}
	float w_silk = (tier < 0.94)
			? (1.0 - smoothstep(0.45, 1.05, filter_s * 50.0)) * smoothstep(0.24, 0.72, fine_fade)
			: 0.0;
	float silk_term = 1.0;
	if (w_silk > 0.01) {
		float f_silk = aurora_fnoise(s * 50.0 + t * 1.98 + seed * 23.1, t * 1.02 - seed * 6.7);
		float silk_bar = smoothstep(-0.18, 0.56, f_silk);
		silk_term = mix(1.0, mix(0.54, 1.28, silk_bar), w_silk);
	}
	float strokes = mix(mix(0.18, 0.26, substorm), plume_term * wisp_term * silk_term, 0.86);
	float surge_gain = mix(0.82, 1.38, surge_pulse);
	// Keep fine ray-reach feathering subtle so the macro top silhouette faithfully follows the smooth upper contour curve.
	ray_reach = mix(mix(0.82, 0.86, substorm), mix(1.16, 1.24, substorm),
			clamp(0.44 * plume_bar + 0.28 * wisp_bar + 0.28 * surge_pulse, 0.0, 1.0));
	zone_noise = 0.65 * f_bundle + 0.35 * f_surge;
	return bundle_mask * surge_gain * mix(1.0, strokes, smoothstep(0.01, 0.14, fine_fade));
}

// Altitude-stratified cool Nordic palette: emerald-jade low curtains (557.7 nm),
// luminous sea-mint / glacier-aqua mid terraces, and ethereal periwinkle / lilac-orchid upper crowns.
vec3 aurora_emission_spectrum(float h_alt, float h_local, float tier, float substorm,
		float zone_coord, float surge_pulse, out vec3 halo_col) {
	const vec3 COL_AURORA_GREEN = vec3(0.11, 0.94, 0.30);
	const vec3 COL_SEA_MINT = vec3(0.07, 0.92, 0.56);
	const vec3 COL_GLACIER_AQUA = vec3(0.08, 0.90, 0.85);
	const vec3 COL_PERIWINKLE = vec3(0.22, 0.35, 0.96);
	const vec3 COL_LAVENDER = vec3(0.56, 0.30, 0.98);
	const vec3 COL_LILAC_ROSE = vec3(0.88, 0.36, 0.88);
	const vec3 COL_INDIGO_MIST = vec3(0.13, 0.21, 0.78);
	float u = fract(zone_coord * 0.15915494);
	vec3 heart = mix(COL_AURORA_GREEN, COL_SEA_MINT, smoothstep(0.00, 0.26, u));
	heart = mix(heart, COL_GLACIER_AQUA, smoothstep(0.26, 0.46, u));
	heart = mix(heart, COL_PERIWINKLE, smoothstep(0.46, 0.60, u));
	heart = mix(heart, COL_LAVENDER, smoothstep(0.58, 0.70, u));
	float rose_peak = smoothstep(0.67, 0.77, u) * (1.0 - smoothstep(0.81, 0.90, u));
	heart = mix(heart, COL_LILAC_ROSE, rose_peak * (0.64 + 0.34 * surge_pulse));
	heart = mix(heart, COL_SEA_MINT, smoothstep(0.84, 0.94, u));
	heart = mix(heart, COL_AURORA_GREEN, smoothstep(0.92, 1.00, u));
	vec3 low_col = mix(COL_AURORA_GREEN, COL_SEA_MINT, 0.20);
	vec3 mid_col = mix(COL_SEA_MINT, COL_GLACIER_AQUA, 0.64);
	vec3 high_col = mix(COL_PERIWINKLE, COL_LAVENDER, 0.56);
	vec3 tier_anchor = mix(low_col, mid_col, smoothstep(0.08, 0.48, tier));
	tier_anchor = mix(tier_anchor, high_col, smoothstep(0.55, 0.96, tier));
	float anchor_mix = mix(0.54, 0.50, tier) * (1.0 - 0.50 * rose_peak);
	heart = mix(heart, tier_anchor, anchor_mix * (1.0 - smoothstep(0.24, 0.68, h_local)));
	vec3 upper = mix(COL_PERIWINKLE, mix(COL_LAVENDER, COL_INDIGO_MIST, 0.50), smoothstep(0.28, 0.88, max(h_alt, h_local)));
	vec3 body = mix(heart, upper, smoothstep(0.32, 0.88, max(h_local * 0.94, h_alt * 0.62)));
	// Keep every floating tier's lower border crisply lit so stacked altitude layers separate cleanly from the starry sky.
	float hem_mask = 1.0 - smoothstep(0.02, 0.18, h_local);
	vec3 low_hem = mix(COL_LILAC_ROSE, COL_AURORA_GREEN, 0.30 * (1.0 - rose_peak));
	vec3 upper_hem = mix(COL_GLACIER_AQUA, COL_LILAC_ROSE, smoothstep(0.45, 0.95, tier) * 0.58);
	vec3 hem = mix(low_hem, upper_hem, smoothstep(0.18, 0.55, tier));
	body = mix(body, hem, hem_mask * (0.28 + 0.34 * substorm + 0.20 * surge_pulse) * 0.60);
	halo_col = mix(mix(body, COL_SEA_MINT, 0.14), COL_INDIGO_MIST, mix(0.44, 0.54, tier));
	return body;
}

vec2 aurora_ribbon_pos(vec2 w, float x_shift, float arch_amp, float arch_freq, float arch_phase,
		float w_amp, float w_freq, float w_speed, float w_phase, float t) {
	float y_wave = arch_amp * sin(w.x * arch_freq + arch_phase)
			+ w_amp * sin(w.x * w_freq + t * w_speed + w_phase);
	return vec2(w.x + x_shift, w.y + y_wave);
}

// Shades a ribbon hit inside pre-clipped smooth [local_base, local_top] contour bounds.
vec3 aurora_shade_ribbon(float core, float halo, float h0, float h1, float h_hit, float dist_hit, float s_hit,
		float d_span, float ds_span, float local_base, float local_top,
		vec4 alt_spec, vec4 style_spec, float t, float elev_detail, float substorm) {
	float ha = max(h0, local_base);
	float hb = min(h1, local_top);
	float cross_blend = smoothstep(0.6, 2.0, d_span);
	float h_eval = mix(0.5 * (ha + hb), h_hit, cross_blend);
	if (h_eval <= local_base || h_eval >= local_top) { return vec3(0.0); }
	float h_cov = mix((hb - ha) / max(h1 - h0, 1e-5), 1.0, cross_blend);
	float h_span = max(local_top - local_base, 0.075);
	float h_rel = h_eval - local_base;
	float h_local = clamp(h_rel / h_span, 0.0, 1.0);
	float bundle_mask = 0.85;
	float surge_pulse = 0.25 * substorm;
	float ray_reach = 1.0;
	float zone_noise = 0.0;
	float filaments = 0.0;
	if (core > 0.0025) {
		float fine_fade = elev_detail * exp(-dist_hit * 0.00042);
		float filter_s = max(ds_span * min(1.0, 1.15 / max(d_span, 0.001)),
				dist_hit * (AURORA_PIXEL_RAD * AURORA_WORLD_TO_CURTAIN * 1.5));
		filaments = fine_fade > 0.01
				? aurora_plume_filaments(s_hit, style_spec.x, alt_spec.w, t, fine_fade, substorm, filter_s,
						bundle_mask, surge_pulse, ray_reach, zone_noise)
				: mix(0.28, 1.10, smoothstep(mix(-0.26, -0.64, substorm), mix(0.56, 0.28, substorm),
						aurora_fnoise(s_hit * 2.4 - t * 0.28 + style_spec.x * 5.3, t * 0.18 + style_spec.x * 2.1)));
	} else {
		float f_b = aurora_fnoise(s_hit * 2.4 - t * 0.28 + style_spec.x * 5.3, t * 0.18 + style_spec.x * 2.1);
		bundle_mask = mix(mix(0.18, 0.26, substorm), 1.18,
				smoothstep(mix(-0.24, -0.58, substorm), mix(0.56, 0.28, substorm), f_b));
		zone_noise = 0.65 * f_b;
	}
	// Asymmetric two-harmonic arc windows break unbroken horizon belts into staggered sweeping sky banners with starry gaps.
	float arc_mod = 0.50 + 0.34 * sin(s_hit * style_spec.z + style_spec.x * 4.3 - t * 0.14)
			+ 0.24 * cos(s_hit * (style_spec.z * 0.57) - style_spec.x * 2.1 + t * 0.09);
	float arc_window = mix(mix(0.14, 0.18, substorm), 1.24, smoothstep(0.16, 0.72, arc_mod));
	float top_fade = (1.0 - smoothstep(0.54, 1.0, h_local)) * (1.0 - smoothstep(0.90, 1.0, h_eval));
	float zone_coord = s_hit * 0.52 + style_spec.y - t * 0.13 + zone_noise * 0.80;
	vec3 halo_col;
	vec3 core_col = aurora_emission_spectrum(h_eval, h_local, alt_spec.w, substorm, zone_coord, surge_pulse, halo_col);
	float halo_v = smoothstep(0.0, 0.06, h_rel) * exp(-h_local * (alt_spec.z * 0.85)) * top_fade;
	vec3 radiance = halo_col * (halo * 0.048 * bundle_mask * mix(0.72, 1.16, surge_pulse) * halo_v);
	if (core > 0.0025) {
		float hem_soft = mix(mix(0.028, 0.017, surge_pulse), mix(0.044, 0.028, surge_pulse), alt_spec.w);
		float decay_norm = (alt_spec.z * mix(1.06, 0.88, substorm)) / ray_reach;
		float hem_rim = 1.0 + mix(0.72, 0.56, alt_spec.w) * exp(-h_local * 6.5);
		float shimmer = 1.0 + 0.18 * sin(h_rel * 15.0 - t * 5.6 + s_hit * 4.2 + style_spec.x * 1.7) * mix(0.45, 1.0, substorm);
		float v_profile = smoothstep(0.0, hem_soft, h_rel) * exp(-h_local * decay_norm) * hem_rim * top_fade;
		radiance += core_col * (core * filaments * v_profile * shimmer);
	}
	// Balance radiance across slim waists and tall sweeping crests so narrow ribbon stretches glow cleanly without fading out.
	float span_boost = clamp(0.28 / h_span, 0.88, 1.80);
	float tier_luma = mix(1.08, 0.94, alt_spec.w) * span_boost * style_spec.w * arc_window * h_cov;
	return radiance * (tier_luma * exp(-dist_hit * AURORA_EXTINCTION_PER_KM));
}

// Evaluates one staggered curtain ribbon over segment [w0, w1] with pre-erf smooth contour culling & exact erf core.
vec3 aurora_eval_ribbon(vec2 w0, vec2 w1, float h0, float h1, float dist0, float dist1,
		float center_y, float half_width, vec4 alt_spec, vec4 style_spec,
		vec4 arch_spec, vec4 wave_spec, float t, float elev_detail, float substorm) {
	// alt_spec = (h_base_nom, h_top_nom, decay_norm, tier); style_spec = (seed, hue_offset, arc_freq, weight)
	if (style_spec.w <= 0.01 || h1 < max(0.0, alt_spec.x - AURORA_HEM_MAX_DIP)
			|| h0 > min(1.0, alt_spec.y + AURORA_TOP_MAX_RISE)) { return vec3(0.0); }
	if (max(w0.y, w1.y) < center_y - AURORA_RIBBON_Y_BOUND || min(w0.y, w1.y) > center_y + AURORA_RIBBON_Y_BOUND) {
		return vec3(0.0);
	}
	vec2 p0 = aurora_ribbon_pos(w0, arch_spec.x, arch_spec.y, arch_spec.z, arch_spec.w,
			wave_spec.x, wave_spec.y, wave_spec.z, wave_spec.w, t);
	vec2 p1 = aurora_ribbon_pos(w1, arch_spec.x, arch_spec.y, arch_spec.z, arch_spec.w,
			wave_spec.x, wave_spec.y, wave_spec.z, wave_spec.w, t);
	float local_frac = clamp((0.5 * (h0 + h1) - alt_spec.x) / max(alt_spec.y - alt_spec.x, 0.14), 0.0, 1.0);
	float width = half_width * mix(0.78, 1.24, local_frac);
	float d0 = (p0.y - center_y) / width;
	float d1 = (p1.y - center_y) / width;
	float d_min = (d0 * d1 <= 0.0) ? 0.0 : min(abs(d0), abs(d1));
	if (d_min > AURORA_MAX_D_ENVELOPE) { return vec3(0.0); }
	// Pure C2 quintic random contours (small gentle bottom drift, broader sweeping top) evaluated before erf/filaments to cull early.
	float s_mid = 0.5 * (p0.x + p1.x);
	float bot_curve = aurora_c2_noise(s_mid * 0.36 + style_spec.x * 3.17, t * 0.040 + style_spec.x * 1.93);
	float top_curve = aurora_c2_noise(s_mid * 0.28 + style_spec.x * 5.41 + 17.3, t * 0.032 - style_spec.x * 2.11);
	float local_base = clamp(alt_spec.x + mix(0.044, 0.062, alt_spec.w) * bot_curve, 0.0, 0.82);
	float local_top = clamp(alt_spec.y + mix(0.130, 0.170, alt_spec.w) * top_curve, local_base + 0.075, 1.0);
	if (h1 <= local_base || h0 >= local_top) { return vec3(0.0); }
	float u_mean = (abs(d0) <= abs(d1)) ? 0.0 : 1.0;
	float core = (d_min < 2.15)
			? aurora_gaussian_segment(d0 * AURORA_CORE_INV_SIGMA, d1 * AURORA_CORE_INV_SIGMA, u_mean)
			: 0.0;
	// Smooth C-infinity halo over the 2.50-width skirt (independent of core u_mean, so zero edge seam at d_min = 2.15).
	float d_mid = 0.5 * (d0 + d1);
	float halo = exp(-d_mid * d_mid * 0.36) * (1.0 - smoothstep(1.50, AURORA_MAX_D_ENVELOPE, d_min));
	if (core + halo * 0.08 < 0.002) { return vec3(0.0); }
	return aurora_shade_ribbon(core, halo, h0, h1, mix(h0, h1, u_mean), mix(dist0, dist1, u_mean),
			mix(p0.x, p1.x, u_mean), abs(d1 - d0), abs(p1.x - p0.x), local_base, local_top,
			alt_spec, style_spec, t, elev_detail, substorm);
}

// Evaluates primary low-tier and orthogonal counter-warped mid/high-tier decks at one altitude knot.
AuroraKnot aurora_warp_knot(vec3 ray_dir, float h_alt, float q_min_y, float q_max_y,
		float t, float elev_detail, float substorm) {
	float h_km = mix(AURORA_BASE_ALTITUDE_KM, AURORA_TOP_ALTITUDE_KM, h_alt);
	float dist = aurora_shell_distance_km(ray_dir.y, h_km);
	vec2 field_xz = ray_dir.xz * dist + vec2(0.0, -(h_km - AURORA_BASE_ALTITUDE_KM) * AURORA_FIELD_DIP_SLOPE);
	vec2 q = field_xz * AURORA_WORLD_TO_CURTAIN;
	if (q.y < q_min_y || q.y > q_max_y) {
		return AuroraKnot(q, q, h_alt, dist);
	}
	vec2 q_macro = q * 0.56;
	vec2 warp1 = vec2(
		aurora_snoise(q_macro + vec2(t * 0.24, -t * 0.11)),
		aurora_snoise(q_macro + vec2(-t * 0.15 + 19.4, t * 0.20 + 7.2))
	);
	vec2 w_low = q + warp1 * vec2(0.34, 0.44);
	// Orthogonal 90-degree remix gives alternating stories independent counter-weaving sweeps at zero extra noise cost.
	vec2 w_alt = q + vec2(warp1.y * 0.32 - warp1.x * 0.16, -warp1.x * 0.40 + warp1.y * 0.16);
	float fold_amp = mix(0.11, 0.19, substorm)
			* mix(0.45, 1.0, elev_detail * exp(-dist * 0.00042))
			* (1.0 - smoothstep(0.62, 0.88, h_alt));
	if (fold_amp > 0.01) {
		vec2 q_mid = w_low * 1.42;
		vec2 warp2 = vec2(
			aurora_snoise(q_mid + vec2(-t * 0.42 + 37.1, t * 0.28 - 11.8)),
			aurora_snoise(q_mid + vec2(t * 0.34 + 5.7, -t * 0.36 + 53.3))
		);
		w_low += warp2 * fold_amp;
		w_alt += vec2(warp2.y, -warp2.x) * (fold_amp * 0.78);
	}
	return AuroraKnot(w_low, w_alt, h_alt, dist);
}

// Story 1 (Low E-region, ~86-277 km): tall foreground cathedral drape, compact horizon ribbon & distant sweeping arc.
vec3 aurora_tier_low(AuroraKnot k0, AuroraKnot k1, float base_y, float t, float elev_detail,
		float substorm, float wa, vec3 w_tier) {
	if (k0.h_alt > 0.54) { return vec3(0.0); }
	vec3 sum = aurora_eval_ribbon(k0.w_low, k1.w_low, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.16, 0.038, vec4(0.06, 0.35, 1.55, 0.00), vec4(1.0, 0.35, 0.82, w_tier.x),
			vec4(0.0, 0.11, 0.34, 0.4), vec4(0.11 * wa, 0.68, -0.54, 0.0), t, elev_detail, substorm);
	sum += aurora_eval_ribbon(k0.w_low, k1.w_low, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.60, 0.042, vec4(0.05, 0.22, 1.80, 0.06), vec4(2.7, 1.95, 1.02, w_tier.y),
			vec4(2.7, -0.13, 0.30, 1.8), vec4(0.14 * wa, 0.82, 0.44, 1.4), t, elev_detail, substorm);
	sum += aurora_eval_ribbon(k0.w_low, k1.w_low, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 1.08, 0.048, vec4(0.09, 0.34, 1.65, 0.12), vec4(8.9, 4.10, 0.74, w_tier.z),
			vec4(-4.1, 0.12, 0.28, -1.1), vec4(-0.13 * wa, 0.60, -0.38, 2.5), t, elev_detail, substorm);
	return sum;
}

// Story 2 (Lower-Mid Floating Terraces, ~140-345 km): compact close ribbon, mid-distance band & tall distant cathedral curtain.
vec3 aurora_tier_low_mid(AuroraKnot k0, AuroraKnot k1, float base_y, float t, float elev_detail,
		float substorm, float wa, vec3 w_tier) {
	if (k1.h_alt < 0.09 || k0.h_alt > 0.69) { return vec3(0.0); }
	vec3 sum = aurora_eval_ribbon(k0.w_alt, k1.w_alt, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.22, 0.036, vec4(0.19, 0.36, 1.75, 0.34), vec4(4.3, 1.25, 0.96, w_tier.x),
			vec4(-3.4, -0.14, 0.36, -0.7), vec4(0.14 * wa, 0.74, -0.46, 0.8), t, elev_detail, substorm);
	sum += aurora_eval_ribbon(k0.w_alt, k1.w_alt, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.58, 0.042, vec4(0.24, 0.45, 1.60, 0.42), vec4(6.1, 2.90, 1.12, w_tier.y),
			vec4(5.1, 0.14, 0.32, 2.3), vec4(-0.15 * wa, 0.84, 0.50, -1.1), t, elev_detail, substorm);
	sum += aurora_eval_ribbon(k0.w_alt, k1.w_alt, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.86, 0.046, vec4(0.18, 0.50, 1.45, 0.36), vec4(11.4, 4.95, 0.80, w_tier.z),
			vec4(1.6, 0.14, 0.29, 0.2), vec4(0.13 * wa, 0.64, 0.36, 3.1), t, elev_detail, substorm);
	return sum;
}

// Story 3 (Upper-Mid Lofted Ribbons, ~205-433 km): nimble floating ribbon perched above Story 2 + soaring upper drape.
vec3 aurora_tier_up_mid(AuroraKnot k0, AuroraKnot k1, float base_y, float t, float elev_detail,
		float substorm, float wa, vec2 w_tier) {
	if (k1.h_alt < 0.27 || k0.h_alt > 0.90) { return vec3(0.0); }
	vec3 sum = aurora_eval_ribbon(k0.w_low, k1.w_low, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.36, 0.040, vec4(0.37, 0.56, 1.70, 0.68), vec4(13.7, 2.55, 1.06, w_tier.x),
			vec4(-5.8, -0.15, 0.32, 1.5), vec4(0.15 * wa, 0.66, -0.36, 1.9), t, elev_detail, substorm);
	sum += aurora_eval_ribbon(k0.w_alt, k1.w_alt, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.78, 0.046, vec4(0.36, 0.71, 1.45, 0.64), vec4(19.2, 5.10, 0.88, w_tier.y),
			vec4(6.3, 0.15, 0.28, -0.4), vec4(-0.14 * wa, 0.58, 0.42, 2.7), t, elev_detail, substorm);
	return sum;
}

// Story 4 (High Canopy Crowns, ~270-490 km): lofty periwinkle-lavender & zenith lilac-orchid arches floating high overhead.
vec3 aurora_tier_high(AuroraKnot k0, AuroraKnot k1, float base_y, float t, float elev_detail,
		float substorm, float wa, vec2 w_tier) {
	if (k1.h_alt < 0.43) { return vec3(0.0); }
	vec3 sum = aurora_eval_ribbon(k0.w_alt, k1.w_alt, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.26, 0.044, vec4(0.52, 0.79, 1.50, 0.90), vec4(16.3, 4.05, 1.14, w_tier.x),
			vec4(7.4, 0.15, 0.30, -1.9), vec4(-0.15 * wa, 0.62, 0.36, 0.4), t, elev_detail, substorm);
	sum += aurora_eval_ribbon(k0.w_low, k1.w_low, k0.h_alt, k1.h_alt, k0.dist, k1.dist,
			base_y - 0.14, 0.046, vec4(0.58, 0.84, 1.40, 1.00), vec4(22.1, 1.45, 0.98, w_tier.y),
			vec4(-2.9, -0.14, 0.27, 2.8), vec4(0.14 * wa, 0.54, -0.30, -1.3), t, elev_detail, substorm);
	return sum;
}

vec3 aurora_preserve_chroma(vec3 radiance) {
	// Strictly cap linear HDR peaks before ACES (~0.92 max) so overlapping curtains glow painterly pastel without clipping white.
	float peak = max(radiance.r, max(radiance.g, radiance.b));
	return radiance / (1.0 + 1.08 * peak);
}

vec3 eval_aurora_full(vec3 ray_dir, float blue_noise) {
	float intensity = aurora_params.x;
	if (intensity <= 0.001 || ray_dir.y <= AURORA_MIN_RAY_Y) { return vec3(0.0); }
	float substorm = aurora_params.y;
	// Keep phase rate constant across substorm transitions so changing geomagnetic activity never jumps curtain phase.
	float t = aurora_params.z * 0.22;
	float base_y = mix(-0.56, -0.28, substorm) + aurora_params.w * 0.22;
	float q_min_y = base_y - 2.35;
	float q_max_y = base_y + 1.35;
	float dist_bot = aurora_shell_distance_km(ray_dir.y, AURORA_BASE_ALTITUDE_KM);
	float dist_top = aurora_shell_distance_km(ray_dir.y, AURORA_TOP_ALTITUDE_KM);
	float qy_bot = (ray_dir.z * dist_bot) * AURORA_WORLD_TO_CURTAIN;
	float qy_top = (ray_dir.z * dist_top - (AURORA_TOP_ALTITUDE_KM - AURORA_BASE_ALTITUDE_KM) * AURORA_FIELD_DIP_SLOPE)
			* AURORA_WORLD_TO_CURTAIN;
	if (max(qy_bot, qy_top) < q_min_y || min(qy_bot, qy_top) > q_max_y) { return vec3(0.0); }
	float horizon_mask = smoothstep(AURORA_MIN_RAY_Y, AURORA_HORIZON_FADE_END_Y, ray_dir.y);
	float elev_detail = smoothstep(0.03, 0.20, ray_dir.y);
	float wa = mix(0.78, 1.12, substorm);
	vec3 w_low = vec3(1.0, mix(0.78, 0.96, smoothstep(0.0, 0.60, substorm)), mix(0.56, 0.86, smoothstep(0.0, 0.72, substorm)));
	vec3 w_lmid = vec3(mix(0.84, 0.96, smoothstep(0.0, 0.56, substorm)), mix(0.54, 0.90, smoothstep(0.06, 0.68, substorm)),
			mix(0.62, 0.88, smoothstep(0.02, 0.74, substorm)));
	vec2 w_umid = vec2(mix(0.80, 0.94, smoothstep(0.0, 0.62, substorm)), mix(0.56, 0.90, smoothstep(0.08, 0.76, substorm)));
	vec2 w_high = vec2(mix(0.68, 0.92, smoothstep(0.0, 0.68, substorm)), mix(0.46, 0.88, smoothstep(0.10, 0.82, substorm)));
	// Analytical erf + sub-interval hem clipping keep 13..18 steps noise-free across the 4-story [88..460 km] shell.
	int steps = int(mix(18.0, 13.0, smoothstep(0.16, 0.68, ray_dir.y)) + 0.5);
	float inv_steps = 1.0 / float(steps);
	AuroraKnot k_prev = aurora_warp_knot(ray_dir, 0.0, q_min_y, q_max_y, t, elev_detail, substorm);
	vec3 accum = vec3(0.0);
	for (int i = 1; i <= steps; i++) {
		float s = (i == steps) ? 1.0 : (float(i) - 0.5 + blue_noise) * inv_steps;
		float h_alt = aurora_alt_curve(s);
		AuroraKnot k_curr = aurora_warp_knot(ray_dir, h_alt, q_min_y, q_max_y, t, elev_detail, substorm);
		float seg_lo = min(min(k_prev.w_low.y, k_curr.w_low.y), min(k_prev.w_alt.y, k_curr.w_alt.y));
		float seg_hi = max(max(k_prev.w_low.y, k_curr.w_low.y), max(k_prev.w_alt.y, k_curr.w_alt.y));
		if (seg_hi >= q_min_y && seg_lo <= q_max_y) {
			vec3 seg = aurora_tier_low(k_prev, k_curr, base_y, t, elev_detail, substorm, wa, w_low)
					+ aurora_tier_low_mid(k_prev, k_curr, base_y, t, elev_detail, substorm, wa, w_lmid)
					+ aurora_tier_up_mid(k_prev, k_curr, base_y, t, elev_detail, substorm, wa, w_umid)
					+ aurora_tier_high(k_prev, k_curr, base_y, t, elev_detail, substorm, wa, w_high);
			accum += seg * (h_alt - k_prev.h_alt);
		}
		k_prev = k_curr;
	}
	float gain = mix(24.0, 19.2, substorm) * intensity;
	return aurora_preserve_chroma(accum * (gain * horizon_mask));
}

// Compact 3-tier reflection evaluator for 96^2 SeaSkyReflection, SH irradiance & far-sea Fresnel.
// Keeps sky/fragment shader DXIL compilation fast without pulling high-frequency filament octaves into sky passes.
vec3 eval_aurora_low(vec3 ray_dir) {
	float intensity = aurora_params.x;
	if (intensity <= 0.001 || ray_dir.y <= AURORA_MIN_RAY_Y) { return vec3(0.0); }
	float substorm = aurora_params.y;
	float t = aurora_params.z * 0.22;
	float base_y = mix(-0.56, -0.28, substorm) + aurora_params.w * 0.22;
	float q_min_y = base_y - 2.30;
	float q_max_y = base_y + 1.30;
	float dist_bot = aurora_shell_distance_km(ray_dir.y, AURORA_BASE_ALTITUDE_KM);
	float dist_top = aurora_shell_distance_km(ray_dir.y, AURORA_TOP_ALTITUDE_KM);
	float qy_bot = (ray_dir.z * dist_bot) * AURORA_WORLD_TO_CURTAIN;
	float qy_top = (ray_dir.z * dist_top - (AURORA_TOP_ALTITUDE_KM - AURORA_BASE_ALTITUDE_KM) * AURORA_FIELD_DIP_SLOPE)
			* AURORA_WORLD_TO_CURTAIN;
	if (max(qy_bot, qy_top) < q_min_y || min(qy_bot, qy_top) > q_max_y) { return vec3(0.0); }
	float horizon_mask = smoothstep(AURORA_MIN_RAY_Y, AURORA_HORIZON_FADE_END_Y, ray_dir.y);
	const vec3 COL_LOW = vec3(0.11, 0.90, 0.36);
	const vec3 COL_MID = vec3(0.08, 0.84, 0.84);
	const vec3 COL_HIGH = vec3(0.46, 0.32, 0.94);
	const vec3 COL_LILAC = vec3(0.76, 0.34, 0.86);
	vec3 accum = vec3(0.0);
	const int STEPS = 6;
	for (int i = 0; i < STEPS; i++) {
		float h_alt = aurora_alt_curve((float(i) + 0.5) / float(STEPS));
		float h_km = mix(AURORA_BASE_ALTITUDE_KM, AURORA_TOP_ALTITUDE_KM, h_alt);
		float dist = aurora_shell_distance_km(ray_dir.y, h_km);
		vec2 q = (ray_dir.xz * dist + vec2(0.0, -(h_km - AURORA_BASE_ALTITUDE_KM) * AURORA_FIELD_DIP_SLOPE)) * AURORA_WORLD_TO_CURTAIN;
		if (q.y < q_min_y || q.y > q_max_y) { continue; }
		vec2 w = q + vec2(
			aurora_snoise(q * 0.56 + vec2(t * 0.24, -t * 0.11)),
			aurora_snoise(q * 0.56 + vec2(-t * 0.15 + 19.4, t * 0.20 + 7.2))
		) * vec2(0.34, 0.44);
		float atten = exp(-dist * AURORA_EXTINCTION_PER_KM);
		float hue_wave = 0.5 + 0.5 * sin(w.x * 0.72 - t * 0.18);
		vec3 col_l = mix(COL_LOW, COL_MID, 0.32 * hue_wave);
		vec3 col_h = mix(COL_HIGH, COL_LILAC, 0.50 * (1.0 - hue_wave));
		float low_offset = (w.y - (base_y - 0.34)) / 0.24;
		float mid_offset = (w.y - (base_y - 0.56 + 0.14 * sin(w.x * 0.65 - t * 0.40))) / 0.26;
		float high_offset = (w.y - (base_y - 0.22 - 0.16 * sin(w.x * 0.52 + t * 0.32))) / 0.28;
		float band_low = exp(-low_offset * low_offset) * smoothstep(0.0, 0.06, h_alt) * exp(-h_alt * 4.4);
		float band_mid = exp(-mid_offset * mid_offset)
				* smoothstep(0.14, 0.26, h_alt) * exp(-max(0.0, h_alt - 0.18) * 3.4) * mix(0.48, 0.88, substorm);
		float band_high = exp(-high_offset * high_offset)
				* smoothstep(0.38, 0.54, h_alt) * exp(-max(0.0, h_alt - 0.46) * 2.4) * mix(0.40, 0.86, substorm);
		accum += (col_l * band_low + COL_MID * band_mid + col_h * band_high) * atten;
	}
	float gain = mix(5.4, 12.2, substorm) * intensity * (1.0 / float(STEPS)) * 1.35;
	return aurora_preserve_chroma(accum * (gain * horizon_mask));
}

// Seamless distant ocean aurora reflection & ambient tint beyond the 2.2 km sea mesh handoff.
vec3 aurora_far_sea_reflection(vec3 view_ray, float squall_weight, float anomaly_weight) {
	if (aurora_params.x <= 0.001 || view_ray.y >= 0.0) { return vec3(0.0); }
	vec3 reflected = normalize(vec3(view_ray.x, -view_ray.y, view_ray.z));
	float grazing = pow(1.0 - clamp(-view_ray.y, 0.0, 1.0), 3.6);
	float fresnel = mix(0.035, mix(0.75, 0.32, squall_weight), grazing) * (1.0 - 0.35 * anomaly_weight);
	vec3 reflected_aurora = eval_aurora_low(reflected) * (1.0 - 0.60 * squall_weight);
	vec3 sea_tint = aurora_ambient * (0.28 * (1.0 - fresnel));
	return sea_tint + reflected_aurora * fresnel;
}

#endif
