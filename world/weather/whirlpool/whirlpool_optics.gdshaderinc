// Stretch-free isotropic flow-map advected whirlpool optics matching watcher's North Atlantic palette.

struct WhirlpoolOptics {
	float foam_core;
	float foam_strands;
	float entrained_air;
	float turquoise_scatter;
	float bowl_occlusion;        // True concave funnel sky/sun shadowing inside the deep throat.
	float ambient_foam_suppress; // Suppresses planar ambient sea whitecaps inside the funnel so they never stretch down walls.
	vec2 ridge_slope;            // Coast-space XZ normal perturbation.
	float activity;
};

WhirlpoolOptics empty_whirlpool_optics() {
	return WhirlpoolOptics(0.0, 0.0, 0.0, 0.0, 0.0, 0.0, vec2(0.0), 0.0);
}

WhirlpoolOptics sample_whirlpool_optics(vec2 coast_xz, float pixel_m, float view_range) {
	if (whirlpool_count <= 0) return empty_whirlpool_optics();
	vec2 chart = ocean_hill_chart_position(coast_xz);
	if (!whirlpool_in_bounds(chart)) return empty_whirlpool_optics();

	const mat2 ROT_OCT1 = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
	const mat2 ROT_OCT2 = mat2(vec2(-0.48, 0.877), vec2(-0.877, -0.48));

	WhirlpoolOptics acc = empty_whirlpool_optics();
	vec2 chart_ridge_slope = vec2(0.0);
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
		float arms_raw = floor(s2.w);
		float arms = max(2.0, arms_raw - 1.0); // 2-4 sweeping primary streams avoid mechanical pinwheel petals.
		float seed = fract(s2.w);
		float phase = s1.w;
		float foam_gain = s3.z * foam_scale;

		// True 3D surface arc-length from pit floor prevents vertical texture stretching on steep funnel walls.
		float bowl_drop = abs(whirlpool_bowl_eval(rho, core, depth).x);
		float rise_from_pit = max(0.0, depth - bowl_drop);
		float arc_ratio = dist_sq > 1e-4 ? sqrt(dist_sq + rise_from_pit * rise_from_pit) / sqrt(dist_sq) : 1.0;
		vec2 p_iso = delta * arc_ratio;

		// Local unit radial & tangential directions in chart XZ for isotropic metric flow advection.
		vec2 r_hat = rho > 1e-4 ? normalize(ell.x * axis_a + ell.y * inv_aspect * axis_b) : axis_a;
		vec2 t_hat = vec2(-r_hat.y, r_hat.x) * spin;
		vec2 flow_dir = normalize(t_hat - 0.28 * r_hat);

		// Dual-phase metric flow-map advection (zero polar pinching, zero UV stretching, zero branch-cut seams).
		float advect_speed = mix(0.24, 0.46, 1.0 - smoothstep(0.18, 0.88, rho));
		float cycle = phase * advect_speed + seed * 5.31;
		float frac0 = fract(cycle);
		float p0 = frac0 - 0.5;
		float p1 = fract(cycle + 0.5) - 0.5;
		float blend0 = 1.0 - abs(2.0 * frac0 - 1.0);
		float travel_m = clamp(radius * 0.16, 2.2, 14.0);

		vec2 pos0 = p_iso - flow_dir * (p0 * travel_m);
		vec2 pos1 = p_iso - flow_dir * (p1 * travel_m);

		// Mutually rotated irrational-ratio octaves eliminate any axis-aligned tiling grid from overhead views.
		float coarse_uv_per_m = 1.0 / clamp(radius * 0.62, 10.0, 56.0);
		float coarse_lod = max(0.0, log2(max(1.0, pixel_m * coarse_uv_per_m * 14.0)));

		float n_coarse = mix(
				textureLod(breakup, pos1 * coarse_uv_per_m + vec2(0.41, 0.23) + seed, coarse_lod).r,
				textureLod(breakup, pos0 * coarse_uv_per_m + seed, coarse_lod).r,
				blend0);
		vec2 rot0 = ROT_OCT1 * pos0;
		vec2 rot1 = ROT_OCT1 * pos1;
		float n_mid = mix(
				textureLod(breakup, rot1 * (coarse_uv_per_m * 1.93) + vec2(0.17, 0.79), coarse_lod + 0.2).r,
				textureLod(breakup, rot0 * (coarse_uv_per_m * 1.93) + vec2(0.63, 0.11), coarse_lod + 0.2).r,
				blend0);
		vec2 fine0 = ROT_OCT2 * (pos0 + (n_coarse - 0.5) * 3.5);
		vec2 fine1 = ROT_OCT2 * (pos1 + (n_coarse - 0.5) * 3.5);
		float n_fine = mix(
				textureLod(breakup, fine1 * (coarse_uv_per_m * 4.17) + vec2(0.29, 0.53), coarse_lod + 0.4).r,
				textureLod(breakup, fine0 * (coarse_uv_per_m * 4.17) + vec2(0.83, 0.37), coarse_lod + 0.4).r,
				blend0);

		// Subtle close-range micro-lace warped by n_coarse so wind_sea_detail never forms a visible grid.
		float web = n_fine;
		if (close_detail > 0.01) {
			float micro_uv = 0.13;
			float micro_lod = max(0.0, log2(max(1.0, pixel_m * micro_uv * 16.0)));
			vec2 warp_m = vec2(n_coarse - 0.5, n_mid - 0.5) * 2.4;
			float w0 = textureLod(wind_sea_detail, (ROT_OCT1 * (pos0 + warp_m)) * micro_uv + seed, micro_lod).b;
			float w1 = textureLod(wind_sea_detail, (ROT_OCT1 * (pos1 + warp_m)) * micro_uv + vec2(0.37 + seed, 0.61 - seed), micro_lod).b;
			web = mix(n_fine, mix(w1, w0, blend0), close_detail * 0.52);
		}

		// Graceful multi-turn sweeping logarithmic spiral streams (160-240 deg wrap around the dark funnel lip).
		float theta = atan(ell.y, ell.x);
		float log_r = log(rho + 0.11);
		float warp = (n_coarse - 0.5) * 2.6 + (n_mid - 0.5) * 1.15;
		float psi1 = arms * (theta - spin * phase * 0.72) + spin * 8.2 * log_r + warp;
		float psi2 = (arms * 2.0 + 1.0) * (theta - spin * phase * 0.92) + spin * 12.0 * log_r - warp * 0.70;
		float arm1 = 0.5 + 0.5 * cos(psi1);
		float arm2 = 0.5 + 0.5 * cos(psi2);

		// Asymmetric organic outer reach so slender trails feather smoothly into calm dark sea.
		float tail_reach = mix(0.62, 0.98, smoothstep(0.42, 0.95, arm1) * (0.40 + 0.60 * n_coarse));
		float outer_fade = (1.0 - smoothstep(tail_reach * 0.50, tail_reach, rho)) * (1.0 - smoothstep(0.88, 1.0, rho));
		float bowl_activity = strength * (1.0 - smoothstep(0.82, 1.0, rho));
		if (bowl_activity <= 0.001) continue;

		// Suppress planar ambient sea whitecaps across the funnel so surrounding foam never stretches down steep walls.
		float suppress = strength * (1.0 - smoothstep(0.55, 0.90, rho));

		// Slender, painterly, broken curved whitewater filaments hugging the upper lip (75-85% glossy dark Atlantic water!).
		float ribbon1 = pow(smoothstep(0.50, 0.99, arm1), 2.15);
		float ribbon2 = pow(smoothstep(0.58, 0.99, arm2), 2.35);
		float break_mask = smoothstep(0.22, 0.82, n_coarse * 0.65 + n_mid * 0.35);
		float ribbon_mask = clamp((ribbon1 * (0.55 + 0.45 * n_mid) + 0.44 * ribbon2 * n_fine) * break_mask, 0.0, 1.0);

		// Foam concentrates along the curved lip & trailing spiral wavelets; stays completely clear of the deep dark throat.
		float lip_band = smoothstep(core * 0.74, core * 1.16, rho) * (1.0 - smoothstep(core * 1.55, 0.86, rho));
		float trailing_wisps = smoothstep(core * 1.10, 0.56, rho) * outer_fade;
		float pit_rho = clamp(rho + (n_coarse - 0.5) * 0.045, 0.0, 1.0);
		float deep_pit_clear = smoothstep(core * 0.72, core * 1.12, pit_rho);

		float raw_foam = (lip_band * (0.14 + 1.25 * ribbon_mask) + trailing_wisps * 0.88 * ribbon_mask)
				* (0.45 + 0.85 * n_fine) * foam_gain * strength * deep_pit_clear;

		float lace = mix(0.40, 1.0, smoothstep(0.18, 0.82, web));
		float foam_strands = clamp(raw_foam * lace * 0.82, 0.0, 0.68);
		float foam_core = clamp(smoothstep(0.54, 1.08, raw_foam * (0.45 + 0.75 * web)) * 0.74, 0.0, 0.64);

		// Realistic concave bowl sky & sun self-occlusion confined inside the pit throat so lip foam stays brightly lit.
		float depth_factor = smoothstep(0.8, 5.0, depth);
		float occlusion = clamp(depth_factor * (1.0 - smoothstep(core * 0.24, core * 1.18, pit_rho)) * eye_scale, 0.0, 0.94);

		// Restrained dark North Atlantic emerald-teal subsurface tint along the curving upper shoulder only.
		float wall_glow_zone = smoothstep(core * 0.82, core * 1.32, pit_rho) * (1.0 - smoothstep(0.45, 0.82, rho));
		float turquoise = clamp(wall_glow_zone * (0.40 + 0.60 * n_mid) * (1.0 - 0.80 * foam_strands) * strength * scatter_scale * 0.34, 0.0, 0.52);
		float air = clamp((0.18 * wall_glow_zone + 0.50 * foam_strands) * strength, 0.0, 0.75);

		// Smooth curving concentric spiral wavelets catch horizon/sunset reflections gracefully around the entire shoulder.
		float ripple_fade = strength * (1.0 - smoothstep(0.76, 0.99, rho)) * smoothstep(core * 0.45, core * 1.05, rho);
		float ridge_wave = -sin(psi1) * 0.14 - sin(psi2) * 0.065;
		float iso_chop = (n_mid - 0.5) * 0.09 + (n_fine - 0.5) * 0.05;
		chart_ridge_slope += ripple_fade * (r_hat * (ridge_wave * 0.88 + iso_chop) + t_hat * (ridge_wave * 0.38));

		acc.foam_core = max(acc.foam_core, foam_core);
		acc.foam_strands = max(acc.foam_strands, foam_strands);
		acc.entrained_air = max(acc.entrained_air, air);
		acc.turquoise_scatter = max(acc.turquoise_scatter, turquoise);
		acc.bowl_occlusion = max(acc.bowl_occlusion, occlusion);
		acc.ambient_foam_suppress = max(acc.ambient_foam_suppress, suppress);
		acc.activity = max(acc.activity, bowl_activity);
	}

	acc.ridge_slope = sea_surface_coast_slope(chart_ridge_slope);
	return acc;
}

vec3 whirlpool_turquoise_radiance(WhirlpoolOptics wp, vec3 sky_column, float sun_vis, float squall_weight, float foam_cover) {
	if (wp.turquoise_scatter <= 0.0) return vec3(0.0);
	// Restrained North Atlantic slate-teal subsurface tone harmonized with watcher's oil-paint sea palette.
	const vec3 FAIR_NORTH_TEAL = vec3(0.018, 0.17, 0.20);
	const vec3 STORM_SLATE_TEAL = vec3(0.014, 0.09, 0.12);
	vec3 tint = mix(FAIR_NORTH_TEAL, STORM_SLATE_TEAL, squall_weight);
	float sun_lift = max(0.0, sea_scatter_to_sun.y) * sun_vis;
	vec3 light = sky_column * 0.90 + sea_scatter_irradiance.rgb * (0.16 * sun_lift);
	return tint * light * (wp.turquoise_scatter * (1.0 - 0.72 * foam_cover));
}
