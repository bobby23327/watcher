vec3 sightline = normalize(eye_to_surface);
	mat3 model = mat3(MODEL_MATRIX);
	vec3 geometric_normal = normalize(model * sea_slope_vector(surface_gradient));
	vec2 parcel = water_position.xz - orbital_sweep;
	mat3 surface_gains = FFT_NOMINAL_WIND_GAINS;
	float capillary_gain = 1.0;
	if ((sea_surface_mask & SEA_SURFACE_PHYSICAL) != 0) {
		SeaSurfaceWaves surface_waves = sea_surface_waves(parcel);
		surface_gains = sea_surface_wind_gains(surface_waves);
		capillary_gain = sea_surface_capillary_gain(surface_waves);
	}
	vec3 wind_gains = vec3(surface_gains[0].x, surface_gains[1].x, surface_gains[2].x);
	vec2 parcel_dx = dFdx(parcel), parcel_dy = dFdy(parcel);
#ifndef OCEAN_FAR_SURFACE
	WaveletInkFootprint ink_filter = ocean_wavelet_footprint();
#endif
	float pixel_span = sqrt(max(dot(parcel_dx, parcel_dx), dot(parcel_dy, parcel_dy)));
	mat2 offshore_grad = ocean_projected_footprint(VERTEX, transpose(model) * mat3(INV_VIEW_MATRIX), PROJECTION_MATRIX, VIEWPORT_SIZE);
	float offshore_pixel = sqrt(max(dot(offshore_grad[0], offshore_grad[0]), dot(offshore_grad[1], offshore_grad[1])));
	float shelf_coverage;
	vec3 sounding = water_sounding(water_position.xz, shelf_coverage);
	bool obstacle_active = voyage_obstacle_active();
	vec4 obstacle_water = obstacle_active ? voyage_obstacle_sample(voyage_obstacle_chart(water_position.xz)) : vec4(0.0);
	const vec3 OBSTACLE_SHADOW_TRANSMISSION = vec3(0.22, 0.37, 0.46);
	vec3 transmission_tint = mix(vec3(1.0), OBSTACLE_SHADOW_TRANSMISSION, obstacle_water.g);
	float column_m = water_position.y - sounding.z;
	float optical_weight = surface_front ? offshore_optical_weight(column_m) : 0.0;
	vec4 obstacle_wave = vec4(0.0);
	if (obstacle_active && optical_weight > 0.0) {
		obstacle_wave = all(equal(parcel, water_position.xz)) ? obstacle_water : voyage_obstacle_sample(voyage_obstacle_chart(parcel));
	}
	// The reconstructed FFT lacks the narrow reflected crest that is already in the mesh tangents.
	optical_weight *= 1.0 - smoothstep(0.02, 0.25, obstacle_wave.a);
	vec2 wave_gains = optical_weight > 0.0 ? offshore_wave_gains(parcel) * (1.0 - obstacle_wave.r) : vec2(1.0);
	vec3 view_ray = PROJECTION_MATRIX[3][3] == 1.0 ? -INV_VIEW_MATRIX[2].xyz : sightline;
	vec2 crest_slope;
	FftOpticalSlopes slope_cache = unused_fft_slopes();
	vec4 crest = resolve_crest_shading(parcel, transpose(model) * view_ray, optical_weight, wave_gains, surface_gains,
			face_slopes.xy, offshore_grad, offshore_pixel, crest_slope, slope_cache);
	vec2 swell_gradient = crest_slope;
	face_wave.zw = crest.xw;
	WhirlpoolOptics wp_opt = empty_whirlpool_optics();
	RogueWaveOptics rw_opt = empty_rogue_wave_optics();
#ifndef OCEAN_DRY_SURFACE
	if (surface_front && !hill_analysis && anomaly < 1.0) {
		if (whirlpool_count > 0) wp_opt = sample_whirlpool_optics(water_position.xz, offshore_pixel, view_range);
		if (rogue_wave_count > 0) rw_opt = sample_rogue_wave_optics(water_position.xz, offshore_pixel, view_range);
		if (ring_wave_count > 0) add_ring_wave_optics(parcel, offshore_pixel, rw_opt);
	}
#endif
	float coast_surf = surface_front ? voyage_coast_surf_foam(shelf_coverage, column_m, obstacle_water, view_range, offshore_pixel) : 0.0;
	float obstacle_foam_keep = voyage_offshore_foam_keep(obstacle_water);
	vec2 offshore_foam = vec2(0.0);
	if (surface_front && obstacle_foam_keep != 0.0 && whitecap_strength != 0.0 && anomaly < 1.0) {
		float crest_film = ordinary_crest_foam(column_m, offshore_pixel, crest.yz);
		offshore_foam = offshore_surface_foam_layers(water_position.xz, parcel + wp_opt.fft_warp_m * 0.55,
				offshore_grad, offshore_pixel, column_m, crest_film);
	}
	float offshore_film_coverage = max(offshore_foam.x * obstacle_foam_keep, coast_surf * 0.88);
	float offshore_bubble_cloud = offshore_foam.y * obstacle_foam_keep;
	const float SOLAR_SCATTER_DEPTH_M = 2.0;
	sea_column_light = surface_front ? vec4(transmission_tint * sea_lamp_column_scatter(sea_water_medium(squall, 0.0), column_m),
			transmission_tint.g * smoothstep(0.0, SOLAR_SCATTER_DEPTH_M, column_m)) : vec4(0.0);
	vec3 offshore_face = vec3(0.0);
	vec4 optical_band_scale = mix(OPTICAL_FAIR_BAND_SLOPE, OPTICAL_SQUALL_BAND_SLOPE, squall);
	float short_optical_keep = dot(optical_band_scale.zw, OPTICAL_SHORT_MESH_BAND_WEIGHTS);
	if (surface_front && column_m > OFFSHORE_OPTICS_DEPTH_M.x) {
		OffshoreFftFootprint slope_footprint = offshore_fft_footprint(offshore_grad, offshore_pixel);
		vec2 fft_parcel = parcel + wp_opt.fft_warp_m;
		if (any(notEqual(fft_parcel, parcel))) slope_cache.mask = 0u;
		if (optical_weight < 1.0) offshore_face = offshore_fft_face(fft_parcel, slope_footprint, column_m, view_range,
				wind_gains * optical_band_scale.yzw, slope_cache);
		if (optical_weight > 0.0) {
			float grid_span = swell_grid_span_at(parcel);
#ifdef OCEAN_DRY_SURFACE
			const WhirlpoolSurface wp_surf = WhirlpoolSurface(0.0, vec2(0.0), 1.0, vec2(0.0));
			const vec4 breaking_wave = vec4(0.0, 0.0, 0.0, 1.0);
#else
			WhirlpoolSurface wp_surf = sample_whirlpool_surface(parcel, grid_span);
			vec4 breaking_wave = sample_breaking_wave_surface(parcel, grid_span);
#endif
			vec4 amplitude = fft_band_gains() * (wave_gains.x * wp_surf.ambient_gain * breaking_wave.w) * vec4(1.0, wind_gains) * optical_band_scale;
			if (amplitude.x > 0.0) amplitude.x *= offshore_swell_transmission(parcel);
			vec3 optics = filtered_fft_optics_cached(fft_parcel, slope_footprint, view_range, 1.0, amplitude, slope_cache);
			// Replace the interpolated spectral slope with the projected pixel's resolved slope.
			optics.xy += hill_face.yz + wp_surf.gradient + breaking_wave.yz - surface_gradient;
			if ((sea_surface_mask & SEA_SURFACE_FOOTPRINT) != 0)
				optics.xy += sea_surface_ring(parcel, grid_span).yz;
			offshore_face = mix(offshore_face, optics, optical_weight);
		}
	}
	if (surface_front && optical_weight < 1.0 && anomaly < 1.0) {
		float calm_mesh_short = (1.0 - optical_weight) * smoothstep(1.5, 6.0, column_m);
		offshore_face.xy -= short_wave_slope * ((1.0 - short_optical_keep) * calm_mesh_short);
	}
	if (wp_opt.activity > 0.0) offshore_face.xy += wp_opt.ridge_slope;
	if (rw_opt.activity > 0.0) {
		offshore_face.xy += rw_opt.ripple_slope;
		offshore_face.z += rw_opt.ripple_variance;
	}
	float calm_ripple_keep = 1.0 - wp_opt.swirl_weight;
	if (surface_front && anomaly < 1.0 && capillary_gain > 0.0 && calm_ripple_keep > 0.001)
		offshore_face += calm_short_ripple_face(parcel, offshore_grad, short_wave_slope, wave_clock, column_m)
				* vec3(vec2(capillary_gain * calm_ripple_keep), capillary_gain * capillary_gain * calm_ripple_keep * calm_ripple_keep);
	float macro_variance = offshore_face.z + mix(sea_pixel_slope_variance(mesh_slopes.zw),
			sea_pixel_slope_variance(surface_gradient + offshore_face.xy), optical_weight);
