// Curved-streamline flow-map advected whirlpool optics & sea-ripple warping (North Atlantic palette).

struct WhirlpoolOptics {
	float foam_core;
	float foam_strands;
	float entrained_air;
	float turquoise_scatter;
	float bowl_occlusion;        // Concave funnel sky/sun shadowing inside the deep pointed throat.
	float ambient_foam_suppress; // Suppresses planar ambient sea whitecaps inside the funnel.
	vec2 ridge_slope;            // Coast-space XZ macro spiral wave ridge slope.
	vec2 water_ripple_slope;     // Coast-space XZ swirled wind_sea_detail + spiral capillary slope.
	float water_ripple_variance; // Subpixel slope variance for GGX roughness/glint.
	vec2 swirl_dir;              // Coast-space XZ local tangential+inward flow heading.
	float swirl_weight;          // Blend weight [0, 1] replacing straight wind ripples with vortex ripples.
	vec2 fft_warp_m;             // Smooth coast-space streamline deflection for incoming ocean swells & ripples.
	float activity;
};

WhirlpoolOptics empty_whirlpool_optics() {
	return WhirlpoolOptics(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, vec2(0.0), vec2(0.0), 0.0, vec2(1.0, 0.0), 0.0, vec2(0.0), 0.0);
}

WhirlpoolOptics sample_whirlpool_optics(vec2 coast_xz, float pixel_m, float view_range) {
	if (whirlpool_count <= 0) return empty_whirlpool_optics();
	vec2 chart = ocean_hill_chart_position(coast_xz);
	if (!whirlpool_in_bounds(chart)) return empty_whirlpool_optics();

	const mat2 ROT_OCT1 = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
	const mat2 ROT_OCT1_INV = mat2(vec2(0.80, -0.60), vec2(0.60, 0.80));
	const float MID_RIPPLE_UV_PER_M = 1.0 / 4.8;
	const float FINE_RIPPLE_UV_PER_M = 1.0 / 1.45;
	float breakup_texels = float(textureSize(breakup, 0).x);
	float detail_texels = float(textureSize(wind_sea_detail, 0).x);

	WhirlpoolOptics acc = empty_whirlpool_optics();
	vec2 chart_ridge_slope = vec2(0.0);
	vec2 chart_ripple_slope = vec2(0.0);
	vec2 chart_swirl_dir = vec2(0.0);
	vec2 chart_fft_warp = vec2(0.0);
	float ripple_weight_sum = 0.0;

	int count = min(whirlpool_count, WHIRLPOOL_MAX_SLOTS);
	float foam_scale = whirlpool_optical.x;
	float scatter_scale = whirlpool_optical.y;
	float eye_scale = whirlpool_optical.z;
	float close_detail = 1.0 - smoothstep(28.0, 95.0, view_range);

	for (int i = 0; i < count; i++) {
		int base = i * 4;
		vec4 s0 = whirlpool_slots[base];
		vec4 s1 = whirlpool_slots[base + 1];
		float strength = s1.z;
		if (strength <= 0.0) continue;

		vec2 delta = chart - s0.xy;
		float radius = s0.z;
		float dist_sq = dot(delta, delta);
		if (dist_sq >= radius * radius) continue;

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
		float depth = s1.x * strength;
		float spin = s3.x < 0.0 ? -1.0 : 1.0;
		float arms = max(2.0, floor(s2.w) - 1.0);
		float seed = fract(s2.w);
		float phase = s1.w;
		float size_foam_balance = mix(0.68, 1.0, smoothstep(14.0, 52.0, radius));
		float foam_gain = s3.z * foam_scale * size_foam_balance;

		// 3D arc-length compensation along the pointed funnel wall prevents texture stretching on steep slopes.
		float tip = whirlpool_effective_tip(core, radius, 0.0);
		float bowl_drop = abs(whirlpool_bowl_eval(rho, tip, depth).x);
		float rise_from_pit = max(0.0, depth - bowl_drop);
		float r_len = sqrt(dist_sq);
		float arc_ratio = r_len > 1e-3 ? sqrt(dist_sq + rise_from_pit * rise_from_pit) / r_len : 1.0;
		vec2 p_iso = delta * arc_ratio;

		// Local radial and tangential unit directions in chart XZ.
		vec2 r_hat = rho > 1e-4 ? normalize(ell.x * axis_a + ell.y * inv_aspect * axis_b) : axis_a;
		vec2 t_hat = vec2(-r_hat.y, r_hat.x) * spin;
		vec2 flow_dir = normalize(t_hat - 0.34 * r_hat);

		// Curved streamline dual-phase flow-map: true orbital rotation + inward suction with zero seams/pinching.
		float inner_boost = 1.0 - smoothstep(0.05, 0.84, rho);
		float cycle = phase * 0.94 + seed * 5.31;
		float frac0 = fract(cycle);
		float p0 = frac0 - 0.5;
		float p1 = fract(cycle + 0.5) - 0.5;
		float blend0 = 1.0 - abs(2.0 * frac0 - 1.0);

		float ang_span = mix(0.28, 0.78, inner_boost);
		float rad_span = mix(0.11, 0.28, inner_boost);
		float ang0 = -spin * p0 * ang_span;
		float ang1 = -spin * p1 * ang_span;
		float c0 = cos(ang0), s0_rot = sin(ang0);
		float c1 = cos(ang1), s1_rot = sin(ang1);
		mat2 rot_back0 = mat2(vec2(c0, s0_rot), vec2(-s0_rot, c0));
		mat2 rot_back1 = mat2(vec2(c1, s1_rot), vec2(-s1_rot, c1));
		mat2 rot_fwd0 = transpose(rot_back0);
		mat2 rot_fwd1 = transpose(rot_back1);

		vec2 pos0 = (rot_back0 * p_iso) * (1.0 + p0 * rad_span);
		vec2 pos1 = (rot_back1 * p_iso) * (1.0 + p1 * rad_span);

		// Properly mip-filtered macro organic turbulence (zero salt-and-pepper aliasing at any range).
		float coarse_uv_per_m = 1.0 / clamp(radius * 0.52, 9.0, 48.0);
		float coarse_lod = max(0.0, log2(max(1.0, pixel_m * coarse_uv_per_m * breakup_texels)));
		float mid_turb_uv = coarse_uv_per_m * 2.13;
		float mid_turb_lod = max(0.0, log2(max(1.0, pixel_m * mid_turb_uv * breakup_texels)));
		float n_coarse = mix(
				textureLod(breakup, pos1 * coarse_uv_per_m + vec2(0.41, 0.23) + seed, coarse_lod).r,
				textureLod(breakup, pos0 * coarse_uv_per_m + seed, coarse_lod).r,
				blend0);
		float n_mid = mix(
				textureLod(breakup, (ROT_OCT1 * pos1) * mid_turb_uv + vec2(0.17, 0.79), mid_turb_lod).r,
				textureLod(breakup, (ROT_OCT1 * pos0) * mid_turb_uv + vec2(0.63, 0.11), mid_turb_lod).r,
				blend0);

		// Swirl the ocean's native wind_sea_detail texture (rg = ripple slopes, b = foam lace, a = slope variance).
		float mid_lod = max(0.0, log2(max(1.0, pixel_m * MID_RIPPLE_UV_PER_M * detail_texels)));
		vec2 warp_m = vec2(n_coarse - 0.5, n_mid - 0.5) * 1.4;
		vec4 mid0 = textureLod(wind_sea_detail, (pos0 + warp_m) * MID_RIPPLE_UV_PER_M + seed, mid_lod);
		vec4 mid1 = textureLod(wind_sea_detail, (pos1 + warp_m) * MID_RIPPLE_UV_PER_M + vec2(0.37, 0.61) + seed, mid_lod);
		vec3 mid_s0 = filtered_wind_slopes(mid0, 1.0);
		vec3 mid_s1 = filtered_wind_slopes(mid1, 1.0);
		vec2 swirled_slope = mix(rot_fwd1 * mid_s1.xy, rot_fwd0 * mid_s0.xy, blend0);
		float swirled_var = mix(mid_s1.z, mid_s0.z, blend0);
		float web = mix(mid1.b, mid0.b, blend0);

		if (close_detail > 0.01) {
			float fine_lod = max(0.0, log2(max(1.0, pixel_m * FINE_RIPPLE_UV_PER_M * detail_texels)));
			vec4 fin0 = textureLod(wind_sea_detail, (ROT_OCT1 * (pos0 + warp_m * 0.6)) * FINE_RIPPLE_UV_PER_M + vec2(0.21, 0.77) + seed, fine_lod);
			vec4 fin1 = textureLod(wind_sea_detail, (ROT_OCT1 * (pos1 + warp_m * 0.6)) * FINE_RIPPLE_UV_PER_M + vec2(0.73, 0.31) + seed, fine_lod);
			vec3 fin_s0 = filtered_wind_slopes(fin0, 0.76);
			vec3 fin_s1 = filtered_wind_slopes(fin1, 0.76);
			vec2 fine_slope = mix(rot_fwd1 * (ROT_OCT1_INV * fin_s1.xy), rot_fwd0 * (ROT_OCT1_INV * fin_s0.xy), blend0);
			swirled_slope += fine_slope * close_detail;
			swirled_var += mix(fin_s1.z, fin_s0.z, blend0) * (close_detail * close_detail);
			web = mix(web, mix(fin1.b, fin0.b, blend0), close_detail * 0.52);
		}

		// Multi-turn lively spiral arms & gleaming concentric-spiral wavelets accelerating into the pointed tip.
		float theta = 0.0;
		if (rho >= 1e-5) theta = atan(ell.y, ell.x);
		float log_r = log(rho + 0.085);
		float warp = (n_coarse - 0.5) * 2.55 + (n_mid - 0.5) * 1.15;
		float psi1 = arms * (theta - spin * phase * 1.15) + spin * 8.6 * log_r + warp;
		float psi2 = (arms * 2.0 + 1.0) * (theta - spin * phase * 1.55) + spin * 13.8 * log_r - warp * 0.75;
		float psi_rip = (arms * 3.0 + 2.0) * (theta - spin * phase * 1.85) + spin * 20.5 * log_r + warp * 0.55;
		float arm1 = 0.5 + 0.5 * cos(psi1);
		float arm2 = 0.5 + 0.5 * cos(psi2);

		float tail_reach = mix(0.64, 0.99, smoothstep(0.38, 0.94, arm1) * (0.40 + 0.60 * n_coarse));
		float outer_fade = (1.0 - smoothstep(tail_reach * 0.50, tail_reach, rho)) * (1.0 - smoothstep(0.88, 1.0, rho));
		float bowl_activity = strength * (1.0 - smoothstep(0.85, 1.0, rho));
		if (bowl_activity <= 0.001) continue;

		// Replace straight ambient wind ripples with swirling vortex ripples across the funnel.
		float local_swirl_w = strength * (1.0 - smoothstep(0.66, 0.99, rho));
		float suppress = strength * (1.0 - smoothstep(0.54, 0.92, rho));

		// Glossy curved spiral wavelets catch horizon/sunset reflections across the dark 75% water surface!
		float wave_band_m = max(radius * 0.042, 0.55);
		float rip_resolved = 1.0 - smoothstep(0.18, 0.75, pixel_m / wave_band_m);
		float spiral_wave_fade = strength * (1.0 - smoothstep(0.78, 0.99, rho)) * smoothstep(tip * 0.55, tip * 1.9, rho);
		float trochoid1 = -(sin(psi1) + 0.34 * sin(2.0 * psi1));
		float trochoid2 = -(sin(psi2) + 0.28 * sin(2.0 * psi2));
		float fine_rip = -sin(psi_rip) * rip_resolved;
		vec2 spiral_normal_dir = normalize(r_hat + 0.44 * t_hat);
		float ripple_amp = mix(0.82, 1.42, inner_boost) * mix(0.88, 1.18, squall);
		vec2 total_ripple = swirled_slope * ripple_amp
				+ spiral_normal_dir * (spiral_wave_fade * (0.20 * trochoid2 + 0.14 * fine_rip));
		float total_var = swirled_var * (ripple_amp * ripple_amp)
				+ (1.0 - rip_resolved * rip_resolved) * 0.015 * spiral_wave_fade;

		// Sculpted spiral wave steps along the funnel wall so dark water clearly shows living rotation.
		float ridge_wave = trochoid1 * 0.22 + trochoid2 * 0.095;
		float iso_chop = (n_mid - 0.5) * 0.09;
		chart_ridge_slope += spiral_wave_fade * (r_hat * (ridge_wave * 0.88 + iso_chop) + t_hat * (ridge_wave * 0.44));

		// Smooth outer streamline deflection bends incoming ocean swells & ripples into the vortex mouth.
		float skirt_warp = strength * smoothstep(0.12, 0.48, rho) * (1.0 - smoothstep(0.62, 1.0, rho));
		float warp_dist = clamp(radius * 0.24, 3.0, 20.0) * skirt_warp;
		chart_fft_warp += (t_hat * 0.86 - r_hat * 0.51) * warp_dist;

		// Slender, painterly, broken curling whitewater ribbons (leaves 70-80% glossy dark swirling water!).
		float ribbon1 = pow(smoothstep(0.46, 0.98, arm1), 1.95);
		float ribbon2 = pow(smoothstep(0.55, 0.99, arm2), 2.15);
		float break_mask = smoothstep(0.22, 0.82, n_coarse * 0.62 + n_mid * 0.38);
		float ribbon_mask = clamp((ribbon1 * (0.58 + 0.42 * n_mid) + 0.48 * ribbon2 * (0.45 + 0.55 * web))
				* mix(0.26, 1.0, break_mask), 0.0, 1.0);

		// Foam spirals deep along the pointed funnel wall while keeping the narrow rounded tip dark & clean.
		float pit_rho = clamp(rho + (n_coarse - 0.5) * 0.030, 0.0, 1.0);
		float deep_pit_clear = smoothstep(tip * 0.95, tip * 2.25, pit_rho);
		float churn_collar = smoothstep(tip * 1.20, 0.24, rho) * (1.0 - smoothstep(0.36, 0.74, rho));
		float outer_trails = smoothstep(0.20, 0.52, rho) * outer_fade;

		float raw_foam = (churn_collar * (0.12 + 1.38 * ribbon_mask) + outer_trails * 0.92 * ribbon_mask)
				* (0.52 + 0.72 * web) * foam_gain * strength * deep_pit_clear;

		float lace = mix(0.42, 1.0, smoothstep(0.20, 0.80, web));
		float foam_strands = clamp(raw_foam * lace * 0.88, 0.0, 0.78);
		float foam_core = clamp(smoothstep(0.46, 1.04, raw_foam * (0.50 + 0.65 * web)) * 0.82, 0.0, 0.76);

		// Sculptural concave shadowing focused tightly in the pointed tip so the 3D funnel walls stay readable!
		float depth_factor = smoothstep(0.8, 5.2, depth);
		float occlusion = clamp(depth_factor * (1.0 - smoothstep(tip * 0.75, core * 0.80, pit_rho)) * eye_scale, 0.0, 0.90);

		// Cold North Atlantic sea-glass teal aeration along the swirling funnel walls between whitewater ribbons.
		float wall_glow_zone = smoothstep(tip * 1.15, 0.24, pit_rho) * (1.0 - smoothstep(0.42, 0.82, rho));
		float turquoise = clamp(wall_glow_zone * (0.42 + 0.58 * n_mid + 0.28 * ribbon1)
				* (1.0 - 0.72 * foam_core) * strength * scatter_scale * 0.44, 0.0, 0.58);
		float air = clamp((0.20 * wall_glow_zone + 0.52 * foam_strands) * strength, 0.0, 0.78);

		chart_ripple_slope += total_ripple * local_swirl_w;
		chart_swirl_dir += flow_dir * local_swirl_w;
		ripple_weight_sum += local_swirl_w;
		acc.water_ripple_variance = max(acc.water_ripple_variance, total_var * local_swirl_w);
		acc.swirl_weight = max(acc.swirl_weight, local_swirl_w);
		acc.foam_core = max(acc.foam_core, foam_core);
		acc.foam_strands = max(acc.foam_strands, foam_strands);
		acc.entrained_air = max(acc.entrained_air, air);
		acc.turquoise_scatter = max(acc.turquoise_scatter, turquoise);
		acc.bowl_occlusion = max(acc.bowl_occlusion, occlusion);
		acc.ambient_foam_suppress = max(acc.ambient_foam_suppress, suppress);
		acc.activity = max(acc.activity, bowl_activity);
	}

	acc.ridge_slope = sea_surface_coast_slope(chart_ridge_slope);
	acc.fft_warp_m = sea_surface_coast_slope(chart_fft_warp);
	if (ripple_weight_sum > 1e-4) {
		acc.water_ripple_slope = sea_surface_coast_slope(chart_ripple_slope / ripple_weight_sum);
		vec2 coast_dir = sea_surface_coast_slope(chart_swirl_dir);
		acc.swirl_dir = length(coast_dir) > 1e-4 ? normalize(coast_dir) : vec2(1.0, 0.0);
	}
	return acc;
}

vec3 whirlpool_turquoise_radiance(WhirlpoolOptics wp, vec3 sky_column, float sun_vis, float squall_weight, float foam_cover) {
	if (wp.turquoise_scatter <= 0.0) return vec3(0.0);
	// Cold North Atlantic sea-glass emerald-teal subsurface aeration harmonized with watcher's oil-paint sea palette.
	const vec3 FAIR_NORTH_TEAL = vec3(0.022, 0.20, 0.23);
	const vec3 STORM_SLATE_TEAL = vec3(0.016, 0.11, 0.14);
	vec3 tint = mix(FAIR_NORTH_TEAL, STORM_SLATE_TEAL, squall_weight);
	float sun_lift = max(0.0, sea_scatter_to_sun.y) * sun_vis;
	vec3 light = sky_column * 0.92 + sea_scatter_irradiance.rgb * (0.18 * sun_lift);
	return tint * light * (wp.turquoise_scatter * (1.0 - 0.68 * foam_cover));
}
