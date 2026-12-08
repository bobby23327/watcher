	const float km_per_metre = 0.001;
	vec3 eye_to_surface = world_surface - CAMERA_POSITION_WORLD;
	float view_range = length(eye_to_surface);
	float view_range_km = view_range * km_per_metre;
#ifdef OCEAN_DRY_SURFACE
	if (!FRONT_FACING) discard;
	const bool surface_front = true;
	const bool hill_analysis = false;
#else
	bool surface_front = FRONT_FACING;
	bool hill_analysis = hill_view_mode >= 3;
#endif
	bool voyage_air = maritime_far_sea_enabled && surface_front && !hill_analysis;
	float handoff = voyage_air ? ocean_horizon_handoff(CAMERA_POSITION_WORLD, eye_to_surface,
			vec2(view_range, -VERTEX.z), SCREEN_UV, INV_PROJECTION_MATRIX, PROJECTION_MATRIX) : 0.0;
	if (handoff >= 1.0) { discard; }

	HillMeshTangents face_geom = ocean_mesh_tangents();
	vec4 face_slopes = face_geom.slopes;
	vec2 surface_gradient = face_slopes.zw;
	inverse_surface_map = face_geom.inverse_map;
	face_wave = face_geom.short_and_compression;
#ifndef OCEAN_DRY_SURFACE
	LaunchWaterline launch = sample_launch_waterline(world_surface, LAUNCH_CONTACT_REACH_M);
	if (launch.clipped) discard;
	if (hidden_by_view_medium(CAMERA_POSITION_WORLD, SCREEN_UV, surface_front)) discard;
#endif
#ifndef OCEAN_OPEN_NEAR
	float connected = tide_pool_ocean_alpha(water_position.xz, water_position.y);
	if (hidden_by_tide_pool(connected)) discard;
#else
	const float connected = 1.0;
#endif
	#include "res://world/weather/ocean_fragment_optics.gdshaderinc"
	float far_weight = voyage_far_surface_weight(view_range, column_m, surface_front);
#ifndef OCEAN_DRY_SURFACE
	float wake_footprint = 0.0;
	float wake_water = 0.0;
	vec4 wake = vec4(0.0);
	if (launch_wake_bounds.w > 0.0 || launch_bow.w > 0.0) {
		wake_footprint = length(fwidth(world_surface.xz));
		wake_water = smoothstep(WATER_EDGE_DEPTH_M, 0.40, column_m) * (1.0 - anomaly);
		if (surface_front && wake_water > 0.0) wake = sample_launch_wake(world_surface.xz, view_range) * wake_water;
		far_weight *= 1.0 - smoothstep(WAKE_DENSITY_CUTOFF, 0.20, max(wake.r, wake.g));
	}
	bool macro_surface = hill_macro_only() || hill_analysis;
#else
	const bool macro_surface = false;
#endif
	#include "res://world/weather/ocean_fragment_depth.gdshaderinc"
	float surface_coverage;
#ifndef OCEAN_DRY_SURFACE
	if (macro_surface) {
		vec3 sky = voyage_deep_sky(reflect(sightline, geometric_normal), CAMERA_POSITION_WORLD, 0.13);
		vec3 deep = transmission_tint * hill_water_tint() * sea_volume_source(sea_water_medium(squall, 0.0), -sightline, water_sky_fill(), sea_sun_visibility);
		EMISSION = hill_analysis ? hill_analysis_color() : mix(deep, sky, sea_rough_fresnel(dot(geometric_normal, -sightline), 0.13, 1.0));
		ALBEDO = vec3(0.0);
		NORMAL = normalize(mat3(VIEW_MATRIX) * geometric_normal);
		ROUGHNESS = 0.13;
		METALLIC = 0.0;
		SPECULAR = 0.0;
		ALPHA = connected;
		sea_foam_light = vec2(0.0);
		sea_glint_variance = 0.0;
		surface_coverage = 0.0;
	} else
#endif
	if (far_weight >= 1.0) {
		#include "res://world/weather/ocean_fragment_depth_outputs.gdshaderinc"
	} else {
		SeaFoamFootprint footprint = SeaFoamFootprint(foam_grad, optical_weight);
		SeaShoreFace shore = sample_shore_face(SCREEN_UV, VERTEX, sightline, geometric_normal, swell_gradient, sounding,
				view_range, INV_PROJECTION_MATRIX, VIEW_MATRIX, surface_front, footprint);
#ifndef OCEAN_DRY_SURFACE
		if (surface_front) add_launch_contact(shore, launch, column_m, view_range);
#endif
		// The opaque offshore surface still contributes where the shore pass has zero coverage.
		if (shore.edge.opacity <= 0.0 && far_weight <= 0.0) discard;
		Whitewater whitewater = shore.whitewater;
		float wp_ambient_keep = 1.0 - wp_opt.ambient_foam_suppress * (1.0 - anomaly);
		whitewater.surface_foam = max(whitewater.surface_foam, offshore_film_coverage) * wp_ambient_keep;
		whitewater.aerated_core *= wp_ambient_keep;
		whitewater.submerged_foam = max(whitewater.submerged_foam, offshore_bubble_cloud * 0.65) * wp_ambient_keep;
		whitewater.entrained_air = max(whitewater.entrained_air, 0.72 * offshore_bubble_cloud * wp_ambient_keep);
		if (surface_front && coast_surf > 0.0) {
			add_breaker_core(whitewater, coast_surf);
			whitewater.entrained_air = max(whitewater.entrained_air, 0.50 * coast_surf);
		}
#ifndef OCEAN_DRY_SURFACE
		if (surface_front && launch.deck_access >= LAUNCH_DECK_CONNECTED) {
			float advancing_foam = (1.0 - smoothstep(LAUNCH_DECK_CONNECTED, 0.77, launch.deck_access)) * 0.26;
			add_breaker_core(whitewater, advancing_foam);
		}
		add_launch_wake(whitewater, wake.rg, world_surface.xz, wake_footprint);
#endif
		if (wp_opt.activity > 0.0) {
			whitewater.surface_foam = max(whitewater.surface_foam, wp_opt.foam_strands);
			add_breaker_core(whitewater, wp_opt.foam_core);
			whitewater.entrained_air = max(whitewater.entrained_air, wp_opt.entrained_air);
			whitewater.submerged_foam = max(whitewater.submerged_foam, wp_opt.turquoise_scatter * 0.16 * (1.0 - wp_opt.bowl_occlusion));
		}
		if (rw_opt.activity > 0.0) {
			whitewater.surface_foam = max(whitewater.surface_foam, rw_opt.foam_strands);
			add_breaker_core(whitewater, rw_opt.foam_core);
			whitewater.entrained_air = max(whitewater.entrained_air, rw_opt.entrained_air);
			whitewater.submerged_foam = max(whitewater.submerged_foam, rw_opt.crest_glow * 0.22);
		}
		float foam = whitewater.surface_foam;
		float ink_gain = capillary_gain * (1.0 - wp_opt.swirl_weight);
		vec2 wavelet_ink = vec2(0.0);
		if (surface_front && ink_gain > 0.0 && foam < 0.50 && connected > 0.0) {
			wavelet_ink = ink_gain * wavelet_ink_coverage(parcel, mat2(parcel_dx, parcel_dy), pixel_span,
					view_range, column_m, vec3(short_wave_slope, mesh_short.z), ink_filter);
		}
		wavelet_ink *= (1.0 - smoothstep(0.025, 0.50, foam)) * connected;
		surface_coverage = foam;
		float reflection_cover = foam_reflection_cover(foam, view_range);
#ifndef OCEAN_OPEN_NEAR
		if (surface_front) shore.lap_slope += coastal_returns(water_position.xz, wave_clock, pixel_span).xy;
#endif
		vec2 ink_relief = dot(wavelet_ink, vec2(0.43, 0.20)) * short_wave_slope;
		vec2 wind_slope;
		float glint_variance;
		vec3 world_normal = sea_normal_with_shore_ripples(surface_gradient, foam, reflection_cover, macro_variance,
				offshore_face.xy + ink_relief, column_m, shore.lap_slope, surface_front, model, capillary_gain, wp_opt,
				ROUGHNESS, glint_variance, wind_slope);
		sea_glint_variance = glint_variance;
		ROUGHNESS = min(1.0, ROUGHNESS * (1.0 - 0.10 * wavelet_ink.x + 0.07 * wavelet_ink.y));
		if (surface_front) {
			ROUGHNESS = sea_rain_roughness(ROUGHNESS, sea_rain_mask, foam);
		}
#ifndef OCEAN_DRY_SURFACE
		if (surface_front && wake_water > 0.0 && (launch_bow.w > 0.0 || wake.r > 0.0)) {
			vec2 slope = launch_bow_slope(world_surface.xz, wake_footprint) * wake_water + wake.ba * 0.18;
			world_normal = launch_wake_normal(world_normal, slope * (1.0 - 0.70 * foam));
		}
#endif
		if (surface_front) world_normal = sanitize_sea_normal(world_normal, -sightline);
		NORMAL = normalize(mat3(VIEW_MATRIX) * world_normal);
		METALLIC = anomaly * 0.185 * (1.0 - foam);
		SPECULAR = sqrt(SEA_NORMAL_INCIDENCE_REFLECTANCE / 0.16);
		sea_foam_light = vec2(whitewater.aerated_core, whitewater.sun_occlusion);
		if (surface_front) {
			vec3 eye_view = PROJECTION_MATRIX[3][3] == 1.0 ? vec3(0.0, 0.0, 1.0) : VIEW;
			SeaRefractionView eye = SeaRefractionView(SCREEN_UV, VERTEX, eye_view, VIEW_MATRIX[1].xyz,
					PROJECTION_MATRIX, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX);
			shade_upper_face(eye, sightline, world_normal, geometric_normal, swell_gradient, mat3(VIEW_MATRIX), sounding, vec2(view_range, shore.path_m),
					shore.edge, connected, whitewater, vec2(reflection_cover, ROUGHNESS), obstacle_water.b, transmission_tint, ALBEDO, EMISSION);
			if (wp_opt.activity > 0.0) {
				float pit_light = mix(1.0, 0.11, wp_opt.bowl_occlusion * (1.0 - anomaly));
				EMISSION *= mix(1.0, pit_light, 1.0 - 0.84 * foam);
				ALBEDO *= mix(1.0, 0.72, wp_opt.bowl_occlusion * (1.0 - anomaly));
				EMISSION += whirlpool_turquoise_radiance(wp_opt, water_column_skylight(), sun_through_wave(), squall, foam) * (1.0 - anomaly);
			}
			if (rw_opt.crest_glow > 0.0) {
				EMISSION += ring_wave_crest_radiance(rw_opt, water_column_skylight(), sun_through_wave(), squall, foam) * (1.0 - anomaly);
			}
			float near_ripple_tone = wind_ripple_tone(wind_slope, ocean_wind, foam);
			if (wp_opt.swirl_weight > 0.0) {
				near_ripple_tone = mix(near_ripple_tone, wind_ripple_tone(wp_opt.water_ripple_slope, wp_opt.swirl_dir, foam), wp_opt.swirl_weight);
			}
			EMISSION *= near_ripple_tone;
			EMISSION *= vec3(1.0) - vec3(0.46, 0.34, 0.25) * wavelet_ink.y;
			EMISSION += (0.22 * EMISSION + 0.055 * water_sky_fill()) * wavelet_ink.x;
			if (sea_rain_mask > 0.001) {
				vec3 mist_color = sea_rain_foot_mist_color(water_sky_fill(), sea_scatter_irradiance.rgb,
						sea_incident_solar_transmission(sun_through_wave()), aurora_ambient, sea_wall_skylight / cloud_wall_light_carriers.z);
				apply_sea_rain_foot_mist(sea_rain_mask, dot(world_normal, -sightline), foam, mist_color, ALBEDO, EMISSION);
			}
			ALPHA = shore.edge.opacity;
		}
#ifndef OCEAN_DRY_SURFACE
		else {
			ALBEDO = vec3(0.0);
			SPECULAR = 0.0;
			EMISSION = shade_lower_face(world_normal, sightline, sounding.xy);
			ALPHA = shore.edge.opacity;
		}
#endif
		if (far_weight > 0.0) {
			blend_voyage_distance_lod(deep, offshore_film_coverage, far_weight,
					NORMAL, ALBEDO, EMISSION, ROUGHNESS, METALLIC, ALPHA, sea_foam_light, surface_coverage);
			sea_glint_variance = mix(sea_glint_variance, deep.glint_variance, far_weight);
		}
#ifndef OCEAN_OPEN_NEAR
		apply_pool_cover(connected, ALBEDO, EMISSION, SPECULAR, ALPHA);
#endif
	}
#ifdef OCEAN_DRY_SURFACE
	const vec2 surface_wake = vec2(0.0);
#else
	vec2 surface_wake = wake.rg;
#endif
	#include "res://world/weather/ocean_fragment_light_outputs.gdshaderinc"
	if (voyage_air) {
		// The curved background already contains distant water along the ray.
		ALPHA *= 1.0 - handoff;
		apply_ocean_view_air(CAMERA_POSITION_WORLD, sightline, view_range, view_range_km, -VERTEX.z,
				ALBEDO, SPECULAR, EMISSION);
	}
