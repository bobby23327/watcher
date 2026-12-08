// Painterly, organic North Atlantic breaking-crest whitewater, torn cascading foam veins & emerald crest glow.
// Domain-warped dual-octave noise eliminates all periodic/checkerboard patterns while keeping 55-65% dark churning sea.
// Reuses ocean's existing wind_sea_detail and breakup textures (zero extra textures or VRAM).

struct RogueWaveOptics {
	float foam_core;
	float foam_strands;
	float entrained_air;
	float crest_glow;
	vec2 ripple_slope;
	float ripple_variance;
	float activity;
};

RogueWaveOptics empty_rogue_wave_optics() {
	return RogueWaveOptics(0.0, 0.0, 0.0, 0.0, vec2(0.0), 0.0, 0.0);
}

RogueWaveOptics sample_rogue_wave_optics(vec2 coast_xz, float pixel_m, float view_range) {
	if (rogue_wave_count <= 0) return empty_rogue_wave_optics();
	vec2 chart = ocean_hill_chart_position(coast_xz);
	if (!rogue_wave_in_bounds(chart)) return empty_rogue_wave_optics();

	const mat2 ROT_NOISE = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
	const float COARSE_UV_PER_M = 1.0 / 24.0;
	const float BREAK_UV_PER_M = 1.0 / 10.5;
	const float MID_UV_PER_M = 1.0 / 4.6;
	const float FINE_UV_PER_M = 1.0 / 1.85;
	float breakup_texels = float(textureSize(breakup, 0).x);
	float detail_texels = float(textureSize(wind_sea_detail, 0).x);
	float close_detail = 1.0 - smoothstep(34.0, 115.0, view_range);

	RogueWaveOptics acc = empty_rogue_wave_optics();
	vec2 chart_ripple = vec2(0.0);
	int count = min(rogue_wave_count, ROGUE_WAVE_MAX_SLOTS);
	float foam_mult = rogue_wave_optical.x;
	float glow_mult = rogue_wave_optical.y;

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
		vec2 trans = vec2(-dir.y, dir.x);
		float s = dot(delta, dir);
		float t = dot(delta, trans);

		float half_len = s1.x;
		float tn = t / half_len;
		float half_thick = s1.y;
		if (abs(tn) >= 1.0 || abs(s) >= half_thick * RW_MAX_SUPPORT_U + RW_MAX_MEANDER_M) continue;

		float phase = s2.y;
		float seed = s2.z;
		float seed_tau = seed * RW_TAU;
		vec2 meander = rw_meander(t, half_thick, phase, seed_tau, 0.25);
		float s_eff = s - meander.x;
		float u = s_eff / half_thick;
		float abs_u = abs(u);
		if (abs_u >= RW_MAX_SUPPORT_U) continue;

		vec4 s3 = rogue_wave_slots[base + 3];
		float w = 1.0 - tn * tn;
		float env = strength * (w * w) * (1.0 - smoothstep(RW_WINDOW_START_U, RW_MAX_SUPPORT_U, abs_u));
		if (env <= 0.002) continue;

		vec2 lobe = rw_lobe(t, half_thick, phase, seed_tau, 0.25);
		vec2 crest = rw_crest_eval(u, s2.w, half_thick, 0.25);
		float u_c = (u - 0.08) / 0.62;
		float chop_env = exp(-u_c * u_c);

		// Two rotated non-aligned organic noise octaves completely avoid any periodic lattice or grid feel.
		vec2 wave_uv_m = vec2(s_eff - phase * 2.7, t + sin(phase * 0.31 + seed_tau) * 1.4);
		float coarse_lod = max(0.0, log2(max(1.0, pixel_m * COARSE_UV_PER_M * breakup_texels)));
		float break_lod = max(0.0, log2(max(1.0, pixel_m * BREAK_UV_PER_M * breakup_texels)));
		float mid_lod = max(0.0, log2(max(1.0, pixel_m * MID_UV_PER_M * detail_texels)));

		float n_coarse = textureLod(breakup, wave_uv_m * COARSE_UV_PER_M + vec2(seed * 3.7, seed * 1.9), coarse_lod).r;
		vec2 rot_m = ROT_NOISE * (wave_uv_m + vec2(n_coarse - 0.5, 0.5 - n_coarse) * 4.5);
		float n_break = textureLod(breakup, rot_m * BREAK_UV_PER_M + vec2(0.41, 0.73) + seed, break_lod).r;

		// Domain-warped lacy foam detail with natural flow streaks running down the plunging front face.
		vec2 vein_uv_m = vec2(wave_uv_m.x * 0.72 + (n_coarse - 0.5) * 4.2, wave_uv_m.y * 1.32 + (n_break - 0.5) * 5.0);
		vec4 mid_tex = textureLod(wind_sea_detail, vein_uv_m * MID_UV_PER_M + seed, mid_lod);
		vec3 mid_slope = filtered_wind_slopes(mid_tex, 1.15);
		float lace = mid_tex.b;

		if (close_detail > 0.01) {
			float fine_lod = max(0.0, log2(max(1.0, pixel_m * FINE_UV_PER_M * detail_texels)));
			vec4 fine_tex = textureLod(wind_sea_detail, (ROT_NOISE * (wave_uv_m + vec2(n_break - 0.5) * 2.2)) * FINE_UV_PER_M + vec2(0.37, 0.61) + seed, fine_lod);
			vec3 fine_slope = filtered_wind_slopes(fine_tex, 0.88);
			mid_slope.xy += fine_slope.xy * close_detail;
			mid_slope.z += fine_slope.z * (close_detail * close_detail);
			lace = mix(lace, fine_tex.b, close_detail * 0.52);
		}

		// Organic noise-dominant breaking foam (zero periodic lattice / waffle patterns!).
		float organic = n_coarse * 0.44 + n_break * 0.34 + lace * 0.22;
		float web_holes = smoothstep(0.30, 0.76, lace * 0.62 + n_break * 0.38);
		float lobe_boost = clamp((lobe.x - 0.58) * 1.25, 0.20, 1.30);
		float u_warped = u + (n_coarse - 0.5) * 0.32 + (n_break - 0.5) * 0.18 + (lace - 0.5) * 0.10;

		// 1. Bright, churning, torn whitewater breaking lip right along the top edge & tall sub-peaks.
		float lip_zone = smoothstep(-0.20, -0.02, u_warped) * (1.0 - smoothstep(0.12, 0.38, u_warped));
		float lip_density = lip_zone * (0.48 + 0.52 * lobe_boost)
				* smoothstep(0.22, 0.74, organic * 0.70 + web_holes * 0.30);

		// 2. Ragged tumbling foam tongues & lacy tendrils pouring down the dark steep front face.
		float spill_zone = smoothstep(0.00, 0.16, u_warped) * (1.0 - smoothstep(0.34, 0.88, u_warped));
		float spill_veins = pow(smoothstep(0.34, 0.82, lace * 0.56 + n_break * 0.28 + n_coarse * 0.16), 1.30);
		float spill_density = spill_zone * spill_veins * (0.46 + 0.54 * lobe_boost);

		// 3. Streaky aerated foam web trailing behind the wave crest down the surfable back slope.
		float wake_zone = smoothstep(-1.58, -0.26, u_warped) * (1.0 - smoothstep(-0.08, 0.08, u_warped));
		float wake_web = pow(smoothstep(0.36, 0.82, lace * 0.62 + n_break * 0.38), 1.40) * 0.58;
		float wake_density = wake_zone * wake_web;

		float foam_gain = clamp(s3.x * foam_mult * 0.82, 0.0, 1.55) * env;
		float raw_strands = max(lip_density * 1.04, max(spill_density * 0.90, wake_density * 0.84)) * foam_gain;
		float foam_strands = clamp(raw_strands, 0.0, 0.84);
		float foam_core = clamp(smoothstep(0.28, 0.84, lip_density * 1.18 * foam_gain) * 0.84, 0.0, 0.82);
		float air = clamp((lip_zone * 0.68 + spill_zone * 0.46 + wake_zone * 0.34) * env * (0.45 + 0.55 * lobe_boost), 0.0, 0.82);

		// 4. Cold North Sea emerald-teal subsurface translucency glowing through the dark upper crest gaps!
		float glow_zone = smoothstep(-0.46, -0.02, u) * (1.0 - smoothstep(0.10, 0.56, u)) * crest.x;
		float crest_glow = clamp(glow_zone * env * lobe_boost * glow_mult * (1.0 - 0.50 * foam_core) * 0.82, 0.0, 0.72);

		float wall_zone = smoothstep(-1.15, -0.12, u) * (1.0 - smoothstep(0.38, 1.05, u)) * env;
		vec2 slope_world = dir * (mid_slope.x * 1.08) + trans * (mid_slope.y * 1.08);
		chart_ripple += slope_world * (wall_zone * (0.65 + 0.68 * chop_env));

		acc.foam_core = max(acc.foam_core, foam_core);
		acc.foam_strands = max(acc.foam_strands, foam_strands);
		acc.entrained_air = max(acc.entrained_air, air);
		acc.crest_glow = max(acc.crest_glow, crest_glow);
		acc.ripple_variance = max(acc.ripple_variance, mid_slope.z * wall_zone * 0.95);
		acc.activity = max(acc.activity, max(wall_zone, wake_zone * env * 0.55));
	}
	acc.ripple_slope = sea_surface_coast_slope(chart_ripple);
	return acc;
}

vec3 rogue_wave_crest_radiance(RogueWaveOptics rw, vec3 sky_column, float sun_vis, float squall_weight, float foam_cover) {
	if (rw.crest_glow <= 0.0) return vec3(0.0);
	const vec3 FAIR_CREST_TEAL = vec3(0.028, 0.25, 0.26);
	const vec3 STORM_CREST_TEAL = vec3(0.020, 0.16, 0.18);
	vec3 tint = mix(FAIR_CREST_TEAL, STORM_CREST_TEAL, squall_weight);
	float sun_lift = max(0.0, sea_scatter_to_sun.y) * sun_vis;
	vec3 light = sky_column * 1.02 + sea_scatter_irradiance.rgb * (0.34 * sun_lift);
	return tint * light * (rw.crest_glow * (1.0 - 0.65 * foam_cover));
}
