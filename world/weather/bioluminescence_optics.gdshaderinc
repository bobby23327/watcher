// Painterly physical bioluminescence (Noctiluca "blue tears") optics for the Voyage ocean.
// Reuses already-bound `breakup` and `wind_sea_detail` samplers (zero extra textures or uniforms)
// and short-circuits completely when outside an active night/storm plankton belt.

const vec3 BIOLUM_ABYSSAL_GLOW = vec3(0.005, 0.095, 0.380);
const vec3 BIOLUM_SUBSURFACE_TEAL = vec3(0.010, 0.240, 0.640);
const vec3 BIOLUM_ELECTRIC_CYAN = vec3(0.045, 0.560, 0.960);
const vec3 BIOLUM_ICE_SPARKLE = vec3(0.420, 0.910, 1.000);
const mat2 BIOLUM_ROT = mat2(vec2(0.80, -0.60), vec2(0.60, 0.80));

vec3 ocean_bioluminescence_radiance(
		vec2 coast_xz,
		float foam,
		float aerated_core,
		vec2 wake,
		float crest_squeeze,
		float crest_elev,
		vec2 surface_gradient,
		float ndotv,
		float view_range,
		float pixel_m) {
	if ((sea_surface_mask & SEA_SURFACE_LIGHT) == 0 || sea_surface_night <= 0.0) return vec3(0.0);

	vec4 patch = sea_surface_patches[6];
	if (patch.w <= 0.0) return vec3(0.0);
	vec4 parameters = sea_surface_patches[7];
	vec2 chart = ocean_hill_chart_position(coast_xz);
	vec2 delta = chart - patch.xy;
	vec2 along = parameters.zw;
	vec2 across = vec2(-along.y, along.x);

	float local_along = dot(delta, along);
	float local_across = dot(delta, across);
	vec2 norm_ellipse = vec2(local_along / patch.z, local_across / parameters.x);
	float r2 = dot(norm_ellipse, norm_ellipse);
	// Early out with margin for organic edge domain-warping.
	if (r2 >= 1.65) return vec3(0.0);

	float breakup_texels = float(textureSize(breakup, 0).x);
	float detail_texels = float(textureSize(wind_sea_detail, 0).x);

	// 1. Organic Langmuir plankton current ribbons (replaces any geometric oval silhouette).
	vec2 drift_uv = vec2(local_along - wave_clock * 0.55,
			local_across + sin(local_along * 0.016 + wave_clock * 0.11) * 10.0);
	float macro_lod = max(0.0, log2(max(1.0, pixel_m * 0.0050 * breakup_texels)));
	float ribbon_lod = max(0.0, log2(max(1.0, pixel_m * 0.0135 * breakup_texels)));
	float macro_n = textureLod(breakup, drift_uv * vec2(0.0038, 0.0068), macro_lod).r;
	vec2 warped = vec2(
			local_along + (macro_n - 0.5) * 48.0,
			local_across + (macro_n - 0.5) * 32.0);
	float warped_r2 = dot(vec2(warped.x / patch.z, warped.y / parameters.x),
			vec2(warped.x / patch.z, warped.y / parameters.x));
	float belt_mask = 1.0 - smoothstep(0.12, 1.04, warped_r2);
	if (belt_mask <= 0.002) return vec3(0.0);

	vec2 streak_uv = vec2(warped.x * 0.0068 - wave_clock * 0.0035, warped.y * 0.022 + (macro_n - 0.5) * 0.72);
	float streak_n = textureLod(breakup, streak_uv, ribbon_lod).r;
	float swirl_uv_lod = max(0.0, log2(max(1.0, pixel_m * 0.028 * breakup_texels)));
	float swirl_n = textureLod(breakup, (BIOLUM_ROT * (warped * 0.026)) + vec2(-wave_clock * 0.006, 0.31), swirl_uv_lod).r;

	// Meandering density field: rich luminous rivers separated by dark troughs.
	float current_ribbon = smoothstep(0.24, 0.80, streak_n * 0.62 + macro_n * 0.24 + swirl_n * 0.14);
	float plankton_density = belt_mask * mix(0.22, 1.0, current_ribbon);

	// 2. Lacy turbulent web & fine filament texture so foam never turns into flat solid slabs.
	float web_lod = max(0.0, log2(max(1.0, pixel_m * 0.115 * detail_texels)));
	vec2 web_uv = (chart - along * (wave_clock * 0.38)) * 0.115;
	float lace_a = textureLod(wind_sea_detail, web_uv + vec2(macro_n * 0.28, -streak_n * 0.28), web_lod).b;
	float close_weight = 1.0 - smoothstep(24.0, 96.0, view_range);
	float lace_b = lace_a;
	if (close_weight > 0.01) {
		float fine_lod = max(0.0, log2(max(1.0, pixel_m * 0.28 * detail_texels)));
		vec2 fine_uv = (BIOLUM_ROT * (chart + across * (wave_clock * 0.26))) * 0.28;
		lace_b = textureLod(wind_sea_detail, fine_uv + vec2(0.37, 0.61), fine_lod).b;
	}
	float filament_web = smoothstep(0.22, 0.86, mix(lace_a, lace_a * 0.52 + lace_b * 0.48, close_weight));

	// 3. Layer A: Smooth, translucent underwater sapphire plume (independent of sharp foam borders!).
	// Glows up through dark wave swells & current ribbons so breaking crests sit inside luminous water.
	float water_transmission = mix(0.38, 1.0, pow(clamp(ndotv, 0.0, 1.0), 0.50));
	float slope_energy = smoothstep(0.08, 0.48, length(surface_gradient));
	float crest_energy = smoothstep(0.06, 0.62, crest_squeeze);
	float swell_lift = smoothstep(-0.10, 0.85, crest_elev);
	float underwater_plume = (0.24 * current_ribbon + 0.34 * slope_energy * swirl_n + 0.48 * crest_energy + 0.28 * swell_lift * current_ribbon)
			* water_transmission;

	// 4. Layer B: Boat wake comet-tail + soft-feathered lacy wave-crest veins (zero hard cutout edges!).
	float wake_foam = clamp(wake.x * 1.35, 0.0, 1.0);
	float wake_trail = clamp(wake.y * 1.05, 0.0, 1.0);
	float wake_energy = max(wake_foam, wake_trail * 0.86);

	// Use quadratic feathering (`foam * foam`) so passive foam edges dissolve smoothly into the underwater blue glow
	// instead of drawing a sharp silhouette around old foam rafts.
	float foam_soft = foam * foam;
	float foam_veins = foam_soft * mix(0.14, 0.92, filament_web) * (0.45 + 0.55 * swirl_n);
	float fresh_break = smoothstep(0.06, 0.62, aerated_core) * mix(0.32, 1.0, filament_web);
	float crest_veins = crest_energy * filament_web * (0.38 + 0.62 * swirl_n);
	float wake_subsurface = smoothstep(0.01, 0.45, wake_energy) * water_transmission;
	float wake_veins = pow(wake_energy, 1.15) * mix(0.48, 1.0, filament_web);

	float subsurface_teal = max(max(foam * 0.24 * swirl_n, wake_subsurface * 0.95), crest_energy * 0.58) * water_transmission;
	float electric_veins = max(max(foam_veins * 0.62, fresh_break * 0.92), max(wake_veins * 1.15, crest_veins * 0.55));

	// 5. Layer C: Delicate glittering micro-sparkles along freshly agitated water & boat wake.
	float sparkle = 0.0;
	if (close_weight > 0.01) {
		float shimmer = 0.50 + 0.50 * sin(wave_clock * 3.4 + (lace_a + lace_b) * 16.0 + local_along * 0.23);
		float speck = pow(clamp(lace_a * lace_b * 1.48, 0.0, 1.0), 5.2) * shimmer;
		float sparkle_drive = max(max(foam_soft * 0.85, fresh_break), max(wake_energy * 1.2, crest_energy * 0.72));
		sparkle = speck * sparkle_drive * close_weight * 1.55;
	}

	float far_soften = mix(1.0, 0.55, smoothstep(85.0, 360.0, view_range));
	vec3 radiance = BIOLUM_ABYSSAL_GLOW * (underwater_plume * 0.72)
			+ BIOLUM_SUBSURFACE_TEAL * (subsurface_teal * 0.58)
			+ BIOLUM_ELECTRIC_CYAN * (electric_veins * 0.78 * far_soften)
			+ BIOLUM_ICE_SPARKLE * (sparkle * 0.80);

	return radiance * (sea_surface_night * patch.w * plankton_density);
}
