float live_surface = surface_front && !hill_analysis ? sea_reference_optics * (1.0 - anomaly) : 0.0;
	if (surface_front && !macro_surface) {
		float biolum_ndotv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
		EMISSION += ocean_bioluminescence_radiance(water_position.xz, surface_coverage, sea_foam_light.x,
				surface_wake, crest_compression, shaded_crest_height, surface_gradient, biolum_ndotv, view_range, pixel_span);
	}
	sea_open_face = live_surface * (1.0 - surface_coverage);
	sea_sun_visibility = surface_front ? sun_through_wave() * mix(1.0, 0.10, wp_opt.bowl_occlusion * (1.0 - anomaly)) : sea_sun_visibility;
	float wet_edge = max(surface_coverage, 0.20 * sea_thin_crest(shaded_crest_height, crest_compression));
	sea_near_rim = transmission_tint.g * live_surface * wet_edge * (1.0 - smoothstep(4.0, 20.0, view_range));
