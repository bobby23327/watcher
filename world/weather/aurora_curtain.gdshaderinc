#ifndef WATCHER_AURORA_CURTAIN
#define WATCHER_AURORA_CURTAIN

// x=effective intensity [0..1.5], y=substorm [0..1], z=aurora_clock (seconds), w=oval_shift [-1..1]
uniform vec4 aurora_params = vec4(0.0);
// Linear RGB low-frequency aurora ambient color for clouds, sea volume scatter & SSS.
uniform vec3 aurora_ambient = vec3(0.0);

const float AURORA_EARTH_RADIUS_KM = 6371.0;
const float AURORA_BASE_ALTITUDE_KM = 105.0;
const float AURORA_TOP_ALTITUDE_KM = 250.0;
const float AURORA_MIN_RAY_Y = 0.014;
const float AURORA_HORIZON_FADE_END_Y = 0.11;
const float AURORA_EXTINCTION_PER_KM = 0.00072;
const float AURORA_FIELD_DIP_SLOPE = 0.26;
const float AURORA_WORLD_TO_CURTAIN = 0.0022;
const float AURORA_ALT_QUAD_BIAS = 0.62;
const float AURORA_CORE_INV_SIGMA = 1.4832397; // sqrt(2.2)
const float AURORA_HALO_INV_SIGMA = 0.48;
const float AURORA_PIXEL_RAD = 0.0018;

vec3 aurora_mod289(vec3 x) {
	return x - floor(x * (1.0 / 289.0)) * 289.0;
}

vec2 aurora_mod289(vec2 x) {
	return x - floor(x * (1.0 / 289.0)) * 289.0;
}

vec3 aurora_permute(vec3 x) {
	return aurora_mod289(((x * 34.0) + 1.0) * x);
}

// Smooth isotropic 2D simplex noise in [-1, 1]: eliminates axis-aligned kinks and periodic tiling.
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

float aurora_gaussian_avg(float x0, float x1) {
	const float HALF_SQRT_PI = 0.886226925;
	float adx = abs(x1 - x0);
	if (adx < 0.04) {
		float xm = 0.5 * (x0 + x1);
		return exp(-xm * xm);
	}
	float e0 = exp(-x0 * x0);
	float e1 = exp(-x1 * x1);
	return HALF_SQRT_PI * max(0.0, aurora_erf_span(x0, x1, e0, e1)) / adx;
}

float aurora_alt_curve(float s) {
	return mix(s, s * s, AURORA_ALT_QUAD_BIAS);
}

// Feathered painterly vertical plumes with travelling solar-wind energy surges.
// filter_s band-limits fine silky streaks before Nyquist on distant or tangential grazing rays.
float aurora_plume_filaments(float s, float seed, float t, float fine_fade, float substorm, float filter_s,
		out float bundle_mask, out float surge_pulse, out float ray_reach, out float zone_noise) {
	float f_bundle = aurora_snoise(vec2(s * 2.6 - t * 0.30 + seed * 5.3, t * 0.20 + seed * 2.1));
	float f_surge = aurora_snoise(vec2(s * 1.25 - t * 0.96 + seed * 3.7, t * 0.34 - seed * 1.9));
	float f_plume = aurora_snoise(vec2(s * 12.0 + t * 0.78 + seed * 11.7, t * 0.46 - seed * 4.9));
	bundle_mask = mix(mix(0.18, 0.30, substorm), 1.15,
			smoothstep(mix(-0.24, -0.66, substorm), mix(0.56, 0.26, substorm), f_bundle));
	surge_pulse = smoothstep(0.18, 0.84, 0.5 + 0.5 * f_surge) * mix(0.45, 1.0, substorm);
	float plume_bar = smoothstep(mix(-0.20, -0.46, substorm), mix(0.54, 0.34, substorm), f_plume);
	float w_plume = 1.0 - smoothstep(0.65, 1.55, filter_s * 12.0);
	float plume_term = mix(0.84, mix(0.16, 1.48, plume_bar), w_plume);
	float w_wisp = (1.0 - smoothstep(0.50, 1.25, filter_s * 28.0)) * smoothstep(0.04, 0.32, fine_fade);
	float wisp_bar = 0.5;
	float wisp_term = 1.0;
	if (w_wisp > 0.01) {
		float f_wisp = aurora_snoise(vec2(s * 28.0 - t * 1.42 - seed * 17.3, t * 0.80 + seed * 8.3));
		wisp_bar = smoothstep(mix(-0.18, -0.40, substorm), mix(0.56, 0.38, substorm), f_wisp);
		wisp_term = mix(1.0, mix(0.28, 1.42, wisp_bar), w_wisp);
	}
	float w_silk = (1.0 - smoothstep(0.45, 1.05, filter_s * 54.0)) * smoothstep(0.24, 0.72, fine_fade);
	float silk_term = 1.0;
	if (w_silk > 0.01) {
		float f_silk = aurora_snoise(vec2(s * 54.0 + t * 2.05 + seed * 23.1, t * 1.06 - seed * 6.7));
		float silk_bar = smoothstep(-0.18, 0.56, f_silk);
		silk_term = mix(1.0, mix(0.52, 1.28, silk_bar), w_silk);
	}
	float strokes = mix(mix(0.16, 0.24, substorm), plume_term * wisp_term * silk_term, 0.86);
	float surge_gain = mix(0.80, 1.38, surge_pulse);
	ray_reach = mix(mix(0.58, 0.74, substorm), mix(1.30, 1.72, substorm),
			clamp(0.44 * plume_bar + 0.28 * wisp_bar + 0.28 * surge_pulse, 0.0, 1.0));
	zone_noise = 0.65 * f_bundle + 0.35 * f_surge;
	return bundle_mask * surge_gain * mix(1.0, strokes, smoothstep(0.01, 0.14, fine_fade));
}

// Cool arctic painterly spectrum: Nordic emerald-jade green, viridian mint, glacier aqua,
// misty periwinkle-indigo & cool pastel lilac-orchid (authentic 557.7 nm green heart, no warm orange bias).
vec3 aurora_emission_spectrum(float h_alt, float substorm, float zone_coord, float surge_pulse, out vec3 halo_col) {
	const vec3 COL_AURORA_GREEN = vec3(0.12, 0.92, 0.30);
	const vec3 COL_SEA_MINT = vec3(0.08, 0.92, 0.56);
	const vec3 COL_GLACIER_AQUA = vec3(0.08, 0.92, 0.84);
	const vec3 COL_PERIWINKLE = vec3(0.22, 0.34, 0.95);
	const vec3 COL_LAVENDER = vec3(0.54, 0.28, 0.98);
	const vec3 COL_LILAC_ROSE = vec3(0.88, 0.36, 0.88);
	const vec3 COL_INDIGO_MIST = vec3(0.12, 0.20, 0.78);
	// Phase u in [0, 1) pairs emerald-jade & glacier-aqua (~48%) with misty indigo & airy lilac-orchid.
	float u = fract(zone_coord * 0.15915494);
	vec3 heart = mix(COL_AURORA_GREEN, COL_SEA_MINT, smoothstep(0.00, 0.22, u));
	heart = mix(heart, COL_GLACIER_AQUA, smoothstep(0.24, 0.42, u));
	heart = mix(heart, COL_PERIWINKLE, smoothstep(0.42, 0.56, u));
	heart = mix(heart, COL_LAVENDER, smoothstep(0.54, 0.66, u));
	float rose_peak = smoothstep(0.64, 0.74, u) * (1.0 - smoothstep(0.78, 0.88, u));
	heart = mix(heart, COL_LILAC_ROSE, rose_peak * (0.68 + 0.32 * surge_pulse));
	heart = mix(heart, COL_SEA_MINT, smoothstep(0.82, 0.93, u));
	heart = mix(heart, COL_AURORA_GREEN, smoothstep(0.91, 1.00, u));
	float green_band = smoothstep(0.03, 0.16, h_alt) * (1.0 - smoothstep(0.26, 0.54, h_alt));
	heart = mix(heart, mix(COL_AURORA_GREEN, COL_SEA_MINT, 0.38), green_band * 0.30 * (1.0 - rose_peak));
	vec3 upper = mix(COL_PERIWINKLE, COL_INDIGO_MIST, smoothstep(0.42, 0.90, h_alt));
	vec3 body = mix(heart, upper, smoothstep(0.30, 0.84, h_alt));
	vec3 hem = mix(COL_LILAC_ROSE, COL_AURORA_GREEN, 0.34 * (1.0 - rose_peak));
	float hem_mask = (1.0 - smoothstep(0.02, 0.17, h_alt)) * (0.26 + 0.36 * substorm + 0.20 * surge_pulse);
	body = mix(body, hem, hem_mask * 0.62);
	halo_col = mix(mix(body, COL_SEA_MINT, 0.18), COL_INDIGO_MIST, 0.48);
	return body;
}

// Evaluates one painterly curtain ribbon over segment [p0, p1] via exact erf core + airy misty atmospheric halo.
vec3 aurora_ribbon_segment(vec2 p0, vec2 p1, float center_y, float half_width, float seed, float hue_offset,
		float h0, float h1, float dist0, float dist1, float t, float elev_detail, float substorm) {
	float width = half_width * mix(0.78, 1.50, 0.5 * (h0 + h1));
	float d0 = (p0.y - center_y) / width;
	float d1 = (p1.y - center_y) / width;
	float d_min = (d0 * d1 <= 0.0) ? 0.0 : min(abs(d0), abs(d1));
	if (d_min > 4.2) { return vec3(0.0); }
	float u_mean;
	float core = aurora_gaussian_segment(d0 * AURORA_CORE_INV_SIGMA, d1 * AURORA_CORE_INV_SIGMA, u_mean);
	float halo = aurora_gaussian_avg(d0 * AURORA_HALO_INV_SIGMA, d1 * AURORA_HALO_INV_SIGMA);
	float h_hit = mix(h0, h1, u_mean);
	float dist_hit = mix(dist0, dist1, u_mean);
	// Keep filaments strictly locked to magnetic field lines (vertical shimmer acts on brightness, never bending rays).
	float s_hit = mix(p0.x, p1.x, u_mean);
	float fine_fade = elev_detail * exp(-dist_hit * 0.00048);
	float sheet_frac = min(1.0, 1.15 / max(abs(d1 - d0), 0.001));
	float filter_s = max(abs(p1.x - p0.x) * sheet_frac, dist_hit * (AURORA_PIXEL_RAD * AURORA_WORLD_TO_CURTAIN * 1.5));
	float bundle_mask = 0.85;
	float surge_pulse = 0.25 * substorm;
	float ray_reach = 1.0;
	float zone_noise = 0.0;
	float filaments = fine_fade > 0.01
			? aurora_plume_filaments(s_hit, seed, t, fine_fade, substorm, filter_s, bundle_mask, surge_pulse, ray_reach, zone_noise)
			: mix(0.28, 1.10, smoothstep(mix(-0.28, -0.72, substorm), mix(0.56, 0.26, substorm),
					aurora_snoise(vec2(s_hit * 2.6 - t * 0.30 + seed * 5.3, t * 0.18 + seed * 2.1))));
	float base_lift = mix(0.055, 0.0, clamp(surge_pulse * 0.75 + 0.35 * bundle_mask, 0.0, 1.0));
	float decay = mix(3.25, 2.35, substorm) / ray_reach;
	float shimmer = 1.0 + 0.18 * sin(h_hit * 12.0 - t * 5.8 + s_hit * 4.2 + seed * 1.7) * mix(0.45, 1.0, substorm);
	float v_profile = smoothstep(base_lift, base_lift + mix(0.072, 0.040, surge_pulse), h_hit) * exp(-h_hit * decay);
	float zone_coord = s_hit * 0.56 + hue_offset - t * 0.14 + zone_noise * 0.85;
	vec3 halo_col;
	vec3 core_col = aurora_emission_spectrum(h_hit, substorm, zone_coord, surge_pulse, halo_col);
	float halo_v = smoothstep(0.0, 0.12, h_hit) * exp(-h_hit * mix(2.55, 1.95, substorm));
	vec3 radiance = core_col * (core * filaments * v_profile * shimmer)
			+ halo_col * (halo * 0.10 * bundle_mask * mix(0.70, 1.20, surge_pulse) * halo_v);
	return radiance * exp(-dist_hit * AURORA_EXTINCTION_PER_KM);
}

// Evaluates warped curtain-space coordinates at one altitude knot; skips fine warp outside the active oval slab.
vec2 aurora_warp_knot(vec3 ray_dir, float h_alt, float base_y, float min_y, float max_y,
		float t, float elev_detail, float substorm, out float dist) {
	float h_km = mix(AURORA_BASE_ALTITUDE_KM, AURORA_TOP_ALTITUDE_KM, h_alt);
	dist = aurora_shell_distance_km(ray_dir.y, h_km);
	vec2 field_xz = ray_dir.xz * dist + vec2(0.0, -(h_km - AURORA_BASE_ALTITUDE_KM) * AURORA_FIELD_DIP_SLOPE);
	vec2 q = field_xz * AURORA_WORLD_TO_CURTAIN;
	vec2 q_macro = q * 0.58;
	vec2 warp1 = vec2(
		aurora_snoise(q_macro + vec2(t * 0.24, -t * 0.11)),
		aurora_snoise(q_macro + vec2(-t * 0.15 + 19.4, t * 0.20 + 7.2))
	);
	vec2 q1 = q + warp1 * vec2(0.36, 0.50);
	if (q1.y < min_y || q1.y > max_y) { return q1; }
	float fine_fade = elev_detail * exp(-dist * 0.00048);
	float fold_amp = mix(0.12, 0.21, substorm) * mix(0.45, 1.0, fine_fade);
	vec2 q_mid = q1 * 1.38;
	vec2 warp2 = vec2(
		aurora_snoise(q_mid + vec2(-t * 0.42 + 37.1, t * 0.28 - 11.8)),
		aurora_snoise(q_mid + vec2(t * 0.34 + 5.7, -t * 0.36 + 53.3))
	);
	return q1 + warp2 * fold_amp;
}

// Evaluates up to four billowing travelling-wave curtains across ray segment [w0, w1].
vec3 aurora_curtain_segment(vec2 w0, vec2 w1, float h0, float h1, float dist0, float dist1,
		float base_y, float min_y, float max_y, float t, float elev_detail, float substorm, float width_scale) {
	if (max(w0.y, w1.y) < min_y || min(w0.y, w1.y) > max_y) { return vec3(0.0); }
	float wave_amp = mix(0.75, 1.15, substorm);
	vec2 p1_0 = w0 + vec2(0.0, 0.11 * wave_amp * sin(w0.x * 0.65 - t * 0.52));
	vec2 p1_1 = w1 + vec2(0.0, 0.11 * wave_amp * sin(w1.x * 0.65 - t * 0.52));
	vec3 total = aurora_ribbon_segment(p1_0, p1_1, base_y, mix(0.050, 0.060, substorm) * width_scale,
			1.0, 0.55, h0, h1, dist0, dist1, t, elev_detail, substorm);
	float c2_weight = mix(0.32, 0.88, smoothstep(0.0, 0.65, substorm));
	vec2 p2_0 = w0 + vec2(2.7, 0.16 * wave_amp * sin(w0.x * 0.82 + t * 0.42 + 1.4));
	vec2 p2_1 = w1 + vec2(2.7, 0.16 * wave_amp * sin(w1.x * 0.82 + t * 0.42 + 1.4));
	total += aurora_ribbon_segment(p2_0, p2_1, base_y - mix(0.50, 0.62, substorm), 0.056 * width_scale,
			2.7, 3.65, h0, h1, dist0, dist1, t, elev_detail, substorm) * c2_weight;
	float c3_weight = smoothstep(0.24, 0.80, substorm) * 0.86;
	if (c3_weight > 0.01) {
		vec2 p3_0 = w0 + vec2(-3.4, -0.18 * wave_amp * sin(w0.x * 0.70 - t * 0.58 - 0.9));
		vec2 p3_1 = w1 + vec2(-3.4, -0.18 * wave_amp * sin(w1.x * 0.70 - t * 0.58 - 0.9));
		total += aurora_ribbon_segment(p3_0, p3_1, base_y + 0.58, 0.060 * width_scale,
				4.3, 1.10, h0, h1, dist0, dist1, t, elev_detail, substorm) * c3_weight;
	}
	float c4_weight = smoothstep(0.52, 0.96, substorm) * 0.76;
	if (c4_weight > 0.01) {
		vec2 p4_0 = w0 + vec2(5.1, 0.15 * wave_amp * cos(w0.x * 0.96 + t * 0.66 + 2.2));
		vec2 p4_1 = w1 + vec2(5.1, 0.15 * wave_amp * cos(w1.x * 0.96 + t * 0.66 + 2.2));
		total += aurora_ribbon_segment(p4_0, p4_1, base_y + 0.28, 0.054 * width_scale,
				6.1, 4.45, h0, h1, dist0, dist1, t, elev_detail, substorm) * c4_weight;
	}
	return total;
}

vec3 aurora_preserve_chroma(vec3 radiance) {
	// Strictly cap linear HDR peaks before ACES (~0.92 max) so overlapping curtains glow painterly pastel without clipping white.
	float peak = max(radiance.r, max(radiance.g, radiance.b));
	return radiance / (1.0 + 1.08 * peak);
}

vec3 eval_aurora_curtain(vec3 ray_dir, float jitter, int steps, float detail_scale, float width_scale, float reflection_boost) {
	float intensity = aurora_params.x;
	if (intensity <= 0.001 || ray_dir.y <= AURORA_MIN_RAY_Y) { return vec3(0.0); }
	float substorm = aurora_params.y;
	// Keep phase rate constant across substorm transitions so changing geomagnetic activity never jumps curtain phase.
	float t = aurora_params.z * 0.22;
	float base_y = mix(-0.90, -0.24, substorm) + aurora_params.w * 0.32;
	float slab_pad = 1.48 + 0.45 * width_scale;
	float min_y = base_y - slab_pad;
	float max_y = base_y + (substorm > 0.20 ? slab_pad : 0.85 + 0.45 * width_scale);
	float horizon_mask = smoothstep(AURORA_MIN_RAY_Y, AURORA_HORIZON_FADE_END_Y, ray_dir.y);
	float elev_detail = smoothstep(0.03, 0.20, ray_dir.y) * detail_scale;
	float inv_steps = 1.0 / float(steps);
	float h_prev = 0.0;
	float dist_prev;
	vec2 w_prev = aurora_warp_knot(ray_dir, 0.0, base_y, min_y, max_y, t, elev_detail, substorm, dist_prev);
	vec3 accum = vec3(0.0);
	for (int i = 1; i <= steps; i++) {
		// Pin shell boundaries to [0, 1] and jitter interior knots; telescoping erf makes the integral invariant to knot placement.
		float s = (i == steps) ? 1.0 : (float(i) - 0.5 + jitter) * inv_steps;
		float h_alt = aurora_alt_curve(s);
		float dist_curr;
		vec2 w_curr = aurora_warp_knot(ray_dir, h_alt, base_y, min_y, max_y, t, elev_detail, substorm, dist_curr);
		vec3 seg = aurora_curtain_segment(w_prev, w_curr, h_prev, h_alt, dist_prev, dist_curr,
				base_y, min_y, max_y, t, elev_detail, substorm, width_scale);
		accum += seg * (h_alt - h_prev);
		w_prev = w_curr;
		h_prev = h_alt;
		dist_prev = dist_curr;
	}
	float gain = mix(11.4, 12.2, substorm) * intensity * reflection_boost;
	return aurora_preserve_chroma(accum * (gain * horizon_mask));
}

vec3 eval_aurora_full(vec3 ray_dir, float blue_noise) {
	return eval_aurora_curtain(ray_dir, blue_noise, 32, 1.0, 1.0, 1.0);
}

// Low-frequency 6-step evaluation anti-aliased for 96^2 SeaSkyReflection & 16^2 SH irradiance.
vec3 eval_aurora_low(vec3 ray_dir) {
	return eval_aurora_curtain(ray_dir, 0.5, 6, 0.0, 1.85, 4.00);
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
