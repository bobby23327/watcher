float projected_ridge_scatter() {
	if (cross_sea_primary.w <= 0.0 || !hill_surface_active
			|| (hill_projection.z == 0.0 && all(equal(hill_orbit_response, vec4(0.0))))) return crossed_ridge_air;
	mat2 inverse_map = mat2(inverse_surface_map.xy, inverse_surface_map.zw);
	return abs(determinant(inverse_map)) < 0.0001 ? crossed_ridge_air : crossed_ridge_scatter(transpose(inverse(inverse_map)));
}

float eroded_foam(float wall, float filter_width, float density) {
	// A margin accounts for the antialiasing shoulder even at zero concentration.
	float threshold = mix(1.18, 0.10, sqrt(clamp(density, 0.0, 1.0)));
	return smoothstep(threshold - filter_width, threshold + filter_width, wall);
}

float offshore_whitecap_gain(vec2 parcel, mat2 gradient, float breaker, float depth_m, float view_range) {
	const vec2 DEPTH_M = vec2(12.0, 22.0);
	const vec2 VIEW_RANGE_M = vec2(24.0, 46.0);
	// Elongate breakup slightly across the wind so breaking crests form ragged curved ribbons instead of round dots.
	const vec2 PATCH_UV_PER_M = vec2(0.038, 0.017);
	const float GROUP_SCALE = 0.36;
	float offshore = smoothstep(DEPTH_M.x, DEPTH_M.y, depth_m) * smoothstep(VIEW_RANGE_M.x, VIEW_RANGE_M.y, view_range);
	if (breaker <= 0.0 || offshore <= 0.0) return 1.0;

	// Filter the patch envelope independently of the microscopic foam walls so grazing rays retain lateral gaps.
	mat2 axes = transpose(wind_frame(normalize(ocean_wind)));
	vec2 uv = (axes * parcel) * PATCH_UV_PER_M;
	vec2 dx = (axes * gradient[0]) * PATCH_UV_PER_M;
	vec2 dy = (axes * gradient[1]) * PATCH_UV_PER_M;
	float group = textureGrad(whitecap_breakup, uv * GROUP_SCALE + vec2(0.31, 0.73), dx * GROUP_SCALE, dy * GROUP_SCALE).r;
	vec2 warped_uv = uv + vec2(0.28, -0.22) * (group - 0.5);
	float patch = textureGrad(whitecap_breakup, warped_uv, dx, dy).r;
	float sea_energy = smoothstep(1.30, 2.50, wave_scale);
	float floor_gain = mix(0.04, 0.20, sea_energy);
	float gain = mix(floor_gain, 1.62, smoothstep(mix(0.38, 0.25, sea_energy), mix(0.62, 0.70, sea_energy), patch));
	float strong = smoothstep(mix(0.68, 0.54, sea_energy), 0.94, breaker);
	if (strong > 0.0 && gain < 1.12) {
		gain = mix(gain, 1.12, strong * smoothstep(0.44, 0.68, group));
	}
	return mix(1.0, gain, offshore);
}

vec3 sea_slope_vector(vec2 slope) {
	return vec3(-slope.x, 1.0, -slope.y);
}

float windrow_foam(vec2 parcel, vec2 swell_gradient) {
	float forcing = windrow_forcing(sea_wind_speed_mps);
	if (forcing <= 0.0 || anomaly >= 1.0 || whitecap_strength == 0.0) return 0.0;
	float rows = windrow_cover(parcel, ripple_headings.zw, wave_clock) * ripple_exposure.y;
	if (ripple_blend < 1.0) {
		float old = windrow_cover(parcel, ripple_headings.xy, wave_clock) * ripple_exposure.x;
		rows = mix(old, rows, ripple_blend);
	}
	float slope = smoothstep(0.02, 0.28, length(swell_gradient));
	return MAX_WINDROW_COVER * rows * slope * forcing * (1.0 - anomaly) * whitecap_strength;
}

float offshore_optical_weight(float column_m) {
	if (!voyage_open_water || anomaly >= 1.0 || hill_macro_only() || hill_view_mode >= 3 ||
			cross_sea_primary.w > 0.0 || cross_sea_secondary.w > 0.0 || hill_fft_frequency() != 1.0)
		return 0.0;
	return smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, column_m);
}

vec2 offshore_wave_gains(vec2 parcel) {
	if (!hill_surface_active) return vec2(1.0);
	HillWaveFrame frame = hill_wave_frame(hill_face, hill_wave_control_mask(parcel));
	return vec2(frame.amplitude * frame.vertical.y, frame.horizontal);
}

vec4 offshore_crest_form(vec2 parcel, float pixel_m, vec2 wave_gains, mat3 wind_gains, out vec2 slope,
		inout FftOpticalSlopes cache) {
	const float CREST_FILTER_PIXELS = 4.0;
	vec3 displacement;
	mat2 mapping;
	vec4 curvature;
	BandedWaveOrbit bands = sample_nominal_crest_orbits(parcel, CREST_FILTER_PIXELS * pixel_m, orbital_steepness,
			wind_gains, curvature, cache);
	sum_wave_orbit_bands(bands, displacement, slope, mapping);
	slope *= wave_gains.x;
	float squeeze = 1.0 - determinant(mat2(1.0) + wave_gains.y * (mapping - mat2(1.0)));
	return vec4(wave_gains.x * vec3(displacement.y, max(displacement.y, bands.detail.displacement.y),
			dot(curvature, CREST_CURVATURE_BAND_WEIGHT)), squeeze);
}

float ordinary_crest_foam(float column_m, float pixel_m, vec2 crest) {
	const vec2 CREST_WIND_MPS = vec2(6.5, 15.0);
	const vec2 GALE_CREST_WIND_MPS = vec2(10.5, 19.0);
	const vec2 GALE_RESOLVED_PEAK_M = vec2(0.35, 1.65);
	if (column_m <= OFFSHORE_WHITECAP_DEPTH_M.x || sea_wind_speed_mps <= CREST_WIND_MPS.x || pixel_m >= GALE_RESOLVED_PEAK_M.y) return 0.0;
	float depth = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, column_m);
	float wind = smoothstep(CREST_WIND_MPS.x, CREST_WIND_MPS.y, sea_wind_speed_mps);
	float gale = smoothstep(GALE_CREST_WIND_MPS.x, GALE_CREST_WIND_MPS.y, sea_wind_speed_mps);
	vec2 resolved_peak_m = mix(vec2(0.22, 0.72), GALE_RESOLVED_PEAK_M, gale);
	float resolved = 1.0 - smoothstep(resolved_peak_m.x, resolved_peak_m.y, pixel_m);
	if (depth * wind * resolved == 0.0) return 0.0;
	vec2 curvature_per_m = mix(vec2(0.21, 0.46), vec2(0.14, 0.38), gale);
	vec2 elevation_m = mix(vec2(0.17, 0.42), vec2(0.12, 0.36), gale);
	float sharp = smoothstep(curvature_per_m.x, curvature_per_m.y, crest.y);
	float peak = smoothstep(elevation_m.x, elevation_m.y, crest.x);
	return mix(0.20, 0.46, gale) * depth * sharp * peak * wind * resolved;
}

float sea_pixel_slope_variance(vec2 slope) {
	vec2 gx = dFdx(slope), gy = dFdy(slope);
	return (dot(gx, gx) + dot(gy, gy)) / 12.0;
}

vec3 water_sky_fill() {
	return sea_sky_fill * (sea_wall_skylight / cloud_wall_light_carriers.z);
}

vec3 water_column_skylight() {
	const vec3 CLEAR_DAY = vec3(0.80, 0.94, 1.14);
	// Desaturated overcast skylight prevents diffuse pelagic water from glowing bright blue under heavy cloud decks.
	const vec3 OVERCAST_DAY = vec3(0.62, 0.68, 0.76);
	const vec3 TWILIGHT = vec3(1.12, 0.94, 0.92);
	const vec3 NIGHT = vec3(0.56, 0.78, 1.00);
	const float FULL_CLOUD_COLOR_SUN_ELEVATION = 0.20;
	// The solar shadow maps switch off at sunset. Fade their color influence before that boundary.
	float cloud_weight = smoothstep(0.0, FULL_CLOUD_COLOR_SUN_ELEVATION, solar_direction.y);
	float shade = (1.0 - sea_incident_solar_transmission(sea_sun_visibility)) * cloud_weight;
	float open_sky = (1.0 - shade) * (1.0 - squall);
	vec3 day = mix(OVERCAST_DAY, CLEAR_DAY, open_sky);
	vec3 filter = mix(NIGHT, day, sky_daylight());
	filter = mix(filter, TWILIGHT, twilight() * open_sky);
	const float WATER_COLUMN_SKY_RETURN = 0.36;
	float wall_sky = sea_wall_skylight / cloud_wall_light_carriers.z;
	vec3 base = water_sky_fill() * filter * WATER_COLUMN_SKY_RETURN;
	return (base + aurora_ambient * (0.30 * wall_sky)) * wave_sky_visibility;
}

float sun_through_wave() {
	return sea_sun_visibility * wave_sun_visibility;
}

vec3 sanitize_sea_normal(vec3 normal_ws, vec3 to_eye) {
	float nv = dot(normal_ws, to_eye);
	if (nv >= MIN_GRAZING_NORMAL_COSINE) return normal_ws;
	return normalize(normal_ws + to_eye * (MIN_GRAZING_NORMAL_COSINE - nv));
}

vec3 sea_deep_body_tint(float column_m, float crest_norm, vec2 macro_slope) {
	float pelagic = smoothstep(4.0, 18.0, column_m) * (1.0 - anomaly);
	if (pelagic <= 0.0) return vec3(1.0);
	float lift = smoothstep(-0.78, 0.65, crest_norm);
	vec3 depth_weight = mix(vec3(0.11, 0.17, 0.26), vec3(1.06, 1.09, 1.11), lift);
	float sun_face = clamp(-dot(macro_slope, coastal_horizontal_direction(sea_scatter_to_sun)), -0.45, 0.45);
	float incident_sun = sea_incident_solar_transmission(sun_through_wave());
	const float OVERCAST_SLOPE_RELIEF = 0.14;
	float relief = 1.0 + sun_face * mix(OVERCAST_SLOPE_RELIEF, 0.32, incident_sun * (1.0 - 0.55 * squall));
	return mix(vec3(1.0), depth_weight * relief, pelagic);
}

#include "res://world/weather/hills/ocean_hill_optics.gdshaderinc"

float reflected_wave_face(vec3 reflection_ray, float roughness, float foam) {
	float crest = sea_thin_crest(shaded_crest_height, crest_compression);
	float wave_horizon = mix(0.11 + 0.08 * squall, -0.02, crest);
	float spread = 0.15 + roughness * roughness;
	float occluded = 1.0 - smoothstep(wave_horizon - spread, wave_horizon + spread, reflection_ray.y);
	return 0.78 * occluded * (1.0 - foam) * (1.0 - anomaly);
}

void blend_sea_horizon(vec3 ray, float range_m, inout vec3 albedo, inout vec3 emission) {
	const vec2 SPRAY_WIND_MPS = vec2(8.5, 22.0);
	const vec2 HAZE_START_M = vec2(300.0, 175.0);
	const vec2 MAX_HORIZON_BLEND = vec2(0.22, 0.44);
	// Keep foreground troughs ink-dark while wind-blown sea mist softens distant wave trains and tall breaking crests.
	float spray_wind = smoothstep(SPRAY_WIND_MPS.x, SPRAY_WIND_MPS.y, sea_wind_speed_mps) * (1.0 - anomaly);
	float start_m = mix(HAZE_START_M.x, HAZE_START_M.y, spray_wind);
	if (range_m <= start_m && spray_wind <= 0.0) return;
	float optical_depth = max(0.0, range_m - start_m) / mix(580.0, 320.0, max(squall, spray_wind));
	float absorbed = 1.0 - exp(-optical_depth * optical_depth);
	float haze = mix(MAX_HORIZON_BLEND.x, MAX_HORIZON_BLEND.y, spray_wind)
			* mix(smoothstep(start_m, 1100.0, range_m), absorbed, sea_reference_optics * (1.0 - anomaly));
	float crest_mist = 0.24 * spray_wind * smoothstep(0.28, 0.92, shaded_crest_height) * smoothstep(65.0, 240.0, range_m);
	haze = clamp(haze + crest_mist * (1.0 - haze), 0.0, 0.68);
	if (haze <= 0.0) return;
	albedo *= 1.0 - haze;
	vec3 horizon = wall_twilight_radiance(horizon_light(ray, squall, anomaly), world_surface * 0.001, ray);
	emission = mix(emission, horizon * wall_horizon_transmission(world_surface, ray, sea_wall_skylight), haze);
}

vec3 offshore_glint(vec3 ray, vec3 normal_ws, float foam, float roughness) {
	if (beacon_lens.w < 1.0) return vec3(0.0);
	float light = beacon_irradiance(world_surface, beacon_lens, beacon_axis, true);
	if (light <= 0.0) return vec3(0.0);
	vec3 incident = normalize(beacon_lens.xyz - world_surface);
	vec3 half_sum = incident - ray;
	vec3 halfway = half_sum * inversesqrt(max(dot(half_sum, half_sum), 0.000001));
	float nl = max(0.0, dot(normal_ws, incident));
	float nv = max(0.0, dot(normal_ws, -ray));
	vec4 cosines = vec4(nl, nv, max(0.0, dot(normal_ws, halfway)), clamp(dot(incident, halfway), 0.0, 1.0));
	const float MAX_SEA_BEACON_GLINT = 3.0;
	vec3 gloss = min(vec3(MAX_SEA_BEACON_GLINT), ggx_reflection(cosines, max(roughness, 0.22),
		vec3(SEA_NORMAL_INCIDENCE_REFLECTANCE), 0.0));
	vec3 water_scatter = sea_column_light.rgb * sea_lamp_surface_transfer(cosines.xy);
	float crest = smoothstep(0.015, 0.21, nl) * (0.22 + 0.38 * (1.0 - nv));
	return light * beacon_radiance.rgb * (foam * (2.5 * nl + crest) + (gloss + water_scatter) * (1.0 - foam));
}

vec3 water_sounding(vec2 coast_xz, out float shelf_coverage) {
#ifdef OCEAN_FAR_SURFACE
	// Tile eligibility proves both survey domains and the active shelf are disjoint.
	shelf_coverage = 0.0;
	return vec3(BED_DEPTH_RANGE_M.y, 0.0, -BED_DEPTH_RANGE_M.y);
#else
	float depth = voyage_shelf_depth(coast_xz, shelf_coverage);
	if (shelf_coverage > 0.0) return vec3(depth, 0.0, -depth);
	vec4 bed = coastal_bed_sample(coast_xz);
	float floor_m = tide_pool_in_survey(coast_xz) ? tide_pool_bed_height(coast_xz) : bed.a;
	return vec3(mix(BED_DEPTH_RANGE_M.x, BED_DEPTH_RANGE_M.y, bed.r), bed.g, floor_m);
#endif
}

float voyage_coast_surf_foam(float shelf_coverage, float column_m, vec4 obstacle_water, float view_range, float pixel_m) {
	const vec2 SIGHT_RANGE_M = vec2(150.0, 310.0);
	const vec2 FOAM_WET_EDGE_M = vec2(0.02, 0.14);
	const vec2 FOAM_DEPTH_M = vec2(0.45, 2.25);
	if (anomaly >= 1.0 || view_range >= SIGHT_RANGE_M.y) return 0.0;
	float activity = smoothstep(0.02, 0.18, wave_scale) * (1.0 - anomaly);
	if (activity <= 0.0) return 0.0;
	float structure_contact = voyage_structure_foam(water_position, view_range, pixel_m, orbital_sweep);
	float solid = voyage_solid_cover(obstacle_water);
	float reef = obstacle_water.b;
	float exposure = clamp(mix(0.24, 1.0, 1.0 - obstacle_water.r) + 0.45 * obstacle_water.a, 0.0, 1.28);
	float outer_depth = mix(FOAM_DEPTH_M.x, FOAM_DEPTH_M.y, 0.35 + 0.65 * squall) * mix(0.75, 1.25, exposure);
	bool shelf_surf = shelf_coverage > 0.0 && column_m > FOAM_WET_EDGE_M.x && column_m < max(0.46, outer_depth);
	float reef_column = reef > 0.0 ? water_position.y - voyage_reef_elevation(reef) : 0.0;
	float reef_depth = mix(0.65, 2.20, 0.35 + 0.65 * squall);
	bool reef_surf = reef > 0.0 && reef_column > -0.18 && reef_column < max(0.62, reef_depth);
	if (!shelf_surf && !reef_surf && solid <= 0.008 && structure_contact <= 0.0) return 0.0;

	float sight = 1.0 - smoothstep(SIGHT_RANGE_M.x, SIGHT_RANGE_M.y, view_range);
	float wave_y = crest_height * wave_scale;
	float crest_lift = smoothstep(-0.12, 0.44, wave_y);
	float wave_drive = mix(0.22 + 0.46 * squall, 1.0, crest_lift) * exposure;

	// Domain-warped North Sea foam web + fine grain matching ocean.gdshader's physical bubble scale.
	vec2 parcel = water_position.xz - orbital_sweep;
	vec2 eddy_uv = parcel * vec2(0.085, 0.055) - ocean_wind * (wave_clock * 0.011);
	float eddy = textureLod(breakup, eddy_uv, 0.0).r;
	vec2 froth_uv = parcel * vec2(0.18, 0.24) + vec2(0.55, -0.38) * eddy - ocean_wind * (wave_clock * 0.016);
	float froth = textureLod(breakup, froth_uv, 0.0).g;

	float density = 0.0;
	if (shelf_surf) {
		// Keep submerged flat sandbars translucent in troughs while passing crests break into lacy surf lines.
		float swash = smoothstep(FOAM_WET_EDGE_M.x, FOAM_WET_EDGE_M.y, column_m)
				* (1.0 - smoothstep(0.16, 0.46, column_m)) * mix(0.45, 0.92, wave_drive);
		float surf_zone = smoothstep(0.14, 0.36, column_m) * (1.0 - smoothstep(0.45, outer_depth, column_m));
		float roll = 0.5 + 0.5 * sin(column_m * 3.4 - wave_clock * 2.2 + 4.8 * eddy);
		float breaker_line = surf_zone * smoothstep(0.32, 0.86, roll) * smoothstep(-0.04, 0.38, wave_y + 0.14 * squall) * exposure;
		density = max(density, shelf_coverage * max(swash, breaker_line * 0.92));
	}
	if (reef_surf) {
		float rock_edge = smoothstep(-0.18, 0.10, reef_column) * (1.0 - smoothstep(0.18, 0.62, reef_column));
		float reef_shoal = smoothstep(0.04, 0.25, reef_column) * (1.0 - smoothstep(0.35, reef_depth, reef_column))
				* smoothstep(-0.04, 0.36, wave_y + 0.16 * squall);
		float reef_roll = 0.55 + 0.45 * sin(reef_column * 3.2 - wave_clock * 2.3 + 5.0 * froth);
		density = max(density, max(rock_edge * mix(0.55, 0.95, wave_drive), reef_shoal * reef_roll * exposure));
	}
	if (solid > 0.008) {
		float edge = smoothstep(0.012, 0.32, solid) * (1.0 - smoothstep(0.76, 0.995, solid));
		float rebound = smoothstep(0.008, 0.14, solid) * smoothstep(0.10, 0.50, obstacle_water.a)
				* (0.35 + 0.65 * smoothstep(-0.04, 0.38, wave_y));
		float lace = 0.58 + 0.42 * sin(dot(parcel, vec2(0.68, -0.54)) - wave_clock * 1.9 + 4.8 * froth);
		density = max(density, max(edge * lace * wave_drive, rebound * 0.78));
	}
	if (structure_contact > 0.0) {
		density = max(density, structure_contact * mix(0.72, 1.18, exposure) * mix(0.68, 1.0, wave_drive));
	}
	if (density <= 0.002) return 0.0;

	float far_filter = smoothstep(55.0, 155.0, view_range);
	float foam_wall = 0.55 + 0.45 * froth;
	if (far_filter < 1.0) {
		float texels = float(textureSize(wind_sea_detail, 0).x);
		vec2 web_uv = parcel * FOAM_WEB_UV_PER_M + vec2(0.28, -0.22) * eddy - wave_clock * vec2(0.018, -0.012);
		float web_mip = max(0.0, log2(max(1.0, pixel_m * 0.20 * texels)));
		float web = textureLod(wind_sea_detail, web_uv, web_mip).b;
		vec2 grain_uv = parcel * (FOAM_WEB_UV_PER_M * FOAM_GRAIN_SCALE) + vec2(-0.34, 0.41) * froth + wave_clock * vec2(0.032, 0.021);
		float grain_mip = max(0.0, log2(max(1.0, pixel_m * 0.74 * texels)));
		float fine = textureLod(wind_sea_detail, grain_uv, grain_mip).b;
		foam_wall = mix(max(web * 0.78, fine * (0.62 + 0.38 * froth)), foam_wall, far_filter);
	}
	float aa = mix(clamp(0.08 + 0.18 * pixel_m, 0.08, 0.24), 0.28, far_filter);
	float lacy = eroded_foam(foam_wall, aa, clamp(density * (0.68 + 0.48 * froth), 0.0, 1.0));
	float core = smoothstep(0.66, 0.96, density) * smoothstep(0.28, 0.70, froth);
	return clamp(mix(lacy * 0.88, 1.0, core) * sight * activity, 0.0, 0.96);
}

vec3 voyage_deep_sky(vec3 ray, vec3 eye_m, float roughness) {
	float open_sector;
	vec3 atlas_ray = wall_reflection_ray(ray, world_surface, eye_m, open_sector);
	if (sea_sky_bound && atlas_ray.y >= SEA_SKY_HORIZON_BLEND_HEIGHT && open_sector <= 0.0) {
		vec3 sky = sample_sea_sky_cache(sea_sky_coordinates(atlas_ray), roughness);
		return voyage_structure_reflected_radiance(sky, world_surface, ray, roughness);
	}
	float horizon_gain = wall_horizon_transmission(world_surface, ray, sea_wall_skylight);
	vec3 open_air = sea_reflection_air(world_surface * 0.001, ray, vec2(squall, anomaly));
	vec3 horizon = open_air * horizon_gain;
	if (!sea_sky_bound || atlas_ray.y <= 0.0) return voyage_structure_reflected_radiance(horizon, world_surface, ray, roughness);
	vec3 sky = sample_sea_sky_cache(sea_sky_coordinates(atlas_ray), roughness);
	float sky_path = mix(horizon_gain, 1.0, smoothstep(0.02, 0.12, ray.y));
	sky = mix(sky, open_air * sky_path, open_sector);
	vec3 radiance = mix(horizon, sky, smoothstep(0.0, SEA_SKY_HORIZON_BLEND_HEIGHT, atlas_ray.y));
	return voyage_structure_reflected_radiance(radiance, world_surface, ray, roughness);
}

float shade_voyage_depth(vec3 ray, vec3 macro_normal, vec2 swell_gradient, float view_range, float macro_variance, vec2 offshore_film, mat2 gradient, mat3 world_to_view, float capillary_gain,
		vec3 transmission_tint, float column_m, float rain_mask, WhirlpoolOptics wp, RogueWaveOptics rw, out vec3 normal, out vec3 pigment, out vec3 emission, out float roughness, out float glint_variance) {
	float resolved = voyage_wind_detail_weight(view_range);
	vec2 parcel = water_position.xz - orbital_sweep;
	vec4 grain = sample_voyage_wind_grain(parcel, ocean_wind, wave_clock, gradient);
	vec4 chop = sample_voyage_wind_chop(parcel, ocean_wind, wave_clock, gradient);
	float amplitude = wind_ripple_amplitude(sea_wind_speed_mps, ripple_gain, anomaly) * capillary_gain;
	WindFace face = voyage_wind_face(grain, resolved, squall, amplitude, ripple_blend, ripple_exposure);
	float chop_resolve = 1.0 - smoothstep(240.0, 850.0, view_range);
	float local_amp = amplitude * mix(ripple_exposure.x, ripple_exposure.y, ripple_blend);
	vec3 chop_slope = filtered_wind_slopes(chop, 0.34 + 0.34 * squall) * vec3(vec2(local_amp), local_amp * local_amp);
	face.slope += chop_slope.xy * chop_resolve;
	face.variance += chop_slope.z + dot(chop_slope.xy, chop_slope.xy) * (1.0 - chop_resolve * chop_resolve);
	if (wp.swirl_weight > 0.0) {
		face.slope = mix(face.slope, wp.water_ripple_slope * mix(0.45, 1.0, resolved), wp.swirl_weight);
		face.variance = mix(face.variance, wp.water_ripple_variance, wp.swirl_weight);
	}
	if (rw.activity > 0.0) {
		face.slope += rw.ripple_slope * mix(0.45, 1.0, resolved);
		face.variance += rw.ripple_variance;
	}
	vec2 ripple = face.slope;
	vec3 world_normal = sanitize_sea_normal(normalize(macro_normal + vec3(ripple.x, 0.0, ripple.y)), -ray);
	float whitecap = smoothstep(0.09, 0.21, crest_compression / hill_foam_threshold(parcel)) * smoothstep(0.16, 0.50, shaded_crest_height);
	whitecap = min(1.0, whitecap * hill_foam_gain(hill_face, normalize(ocean_wind)));
	float local_crest = resolved > 0.0 ? crest_front_breaking(parcel, whitecap) : whitecap;
	float breaker = mix(whitecap, local_crest, resolved);
	float far_onset = mix(0.20, 0.12, squall);
	breaker = clamp((breaker - far_onset) / (1.0 - far_onset), 0.0, 1.0);
	float lace_wall = 0.52 * grain.b + 0.48 * chop.b;
	// Carry broken whitecap ribbons onto distant storm swell crests beyond the 120 m history domain.
	float far_energy = smoothstep(1.30, 2.50, wave_scale) * smoothstep(110.0, 280.0, view_range) * (1.0 - smoothstep(750.0, 1450.0, view_range));
	float distant_ridge = far_energy * smoothstep(0.38, 0.95, shaded_crest_height) * smoothstep(0.18, 0.58, length(swell_gradient))
			* smoothstep(0.34, 0.72, lace_wall) * 0.52;
	float fresh = max(breaker * mix(0.48, smoothstep(0.30, 0.74, lace_wall), max(resolved, 0.60 * chop_resolve)), distant_ridge) * (1.0 - anomaly);
	fresh = min(1.0, fresh * offshore_whitecap_gain(parcel, gradient, max(breaker, distant_ridge), column_m / shoreline_extent, view_range));
	float ambient_keep = 1.0 - wp.ambient_foam_suppress * (1.0 - anomaly);
	fresh *= ambient_keep;
	float far_windrow = windrow_foam(parcel, swell_gradient);
	float suppressed_film = max(offshore_film.x, 0.60 * far_windrow) * ambient_keep;
	float wp_foam = max(wp.foam_strands, wp.foam_core) * (1.0 - anomaly);
	float wp_core = wp.foam_core * (1.0 - anomaly);
	float rw_foam = max(rw.foam_strands, rw.foam_core) * (1.0 - anomaly);
	float rw_core = rw.foam_core * (1.0 - anomaly);
	float foam = max(max(fresh, suppressed_film), max(wp_foam, rw_foam));
	roughness = mix(wind_face_roughness(face, macro_variance, glint_variance), THICK_FOAM_ROUGHNESS, foam);
	roughness = sea_rain_roughness(roughness, rain_mask, foam);
	float fresnel = sea_rough_fresnel(dot(world_normal, -ray), roughness, sea_reference_optics * (1.0 - anomaly));
	float core_share = clamp(max(max(wp_core, rw_core), 0.58 * fresh) / max(foam, 0.001), 0.0, 1.0);
	pigment = mix(FOAM_STRAND_ALBEDO, AERATED_CORE_ALBEDO, core_share) * foam;
	normal = normalize(world_to_view * world_normal);
	float bubble_cloud = clamp(max(max(offshore_film.y, 0.45 * breaker), 0.95 * far_windrow) * ambient_keep, 0.0, 1.0) * (1.0 - anomaly);
	float air = max(sea_reference_optics * max(max(0.24 * breaker, 0.65 * bubble_cloud), 0.65 * projected_ridge_scatter()) * ambient_keep,
			max(wp.entrained_air, rw.entrained_air) * (1.0 - anomaly));
	vec3 sky_col = water_column_skylight();
	vec3 volume = transmission_tint * hill_water_tint() * sea_deep_body_tint(column_m, shaded_crest_height, swell_gradient)
			* sea_volume_source(sea_water_medium(squall, air), -ray, sky_col, sun_through_wave());
	vec3 bubble_pigment = SUBMERGED_FOAM_ALBEDO * exp(-1.1 * RESIDUAL_BUBBLE_DEPTH_M * SEA_EXTINCTION_PER_M);
	volume += bubble_pigment * water_sky_fill() * (0.62 * mix(0.32, 1.0, wave_sky_visibility) * bubble_cloud * (1.0 - foam)) * transmission_tint;
	if (wp.activity > 0.0) {
		float pit_light = mix(1.0, 0.11, wp.bowl_occlusion * (1.0 - anomaly));
		volume *= pit_light;
		volume += whirlpool_turquoise_radiance(wp, sky_col, sun_through_wave(), squall, foam) * (1.0 - anomaly);
	}
	if (rw.crest_glow > 0.0) {
		volume += ring_wave_crest_radiance(rw, sky_col, sun_through_wave(), squall, foam) * (1.0 - anomaly);
	}
	vec3 far_reflect = reflect(ray, world_normal);
	vec3 far_sample_ray = normalize(vec3(far_reflect.x, max(far_reflect.y, MIN_REFLECTION_SKY_Y), far_reflect.z));
	vec3 reflection = voyage_deep_sky(far_sample_ray, world_surface - ray * view_range, roughness);
	reflection = mix(reflection, volume, reflected_wave_face(far_reflect, roughness, foam));
	reflection *= mix(0.22, 1.0, wave_sky_visibility);
	if (wp.bowl_occlusion > 0.0) {
		// Deep concave funnel walls occlude bright horizon sky reflections while keeping 3D tip geometry readable.
		reflection *= mix(1.0, 0.10, wp.bowl_occlusion * (1.0 - anomaly));
	}
	vec3 wp_foam_sky = water_sky_fill() * mix(1.0, 0.62, wp.bowl_occlusion * (1.0 - anomaly));
	if (wp_foam > 0.0 || rw_foam > 0.0) {
		float dusk_catch = (1.0 - smoothstep(0.18, 0.42, sea_scatter_to_sun.y)) * smoothstep(-0.04, 0.06, sea_scatter_to_sun.y);
		wp_foam_sky += (water_sky_fill() * 0.48 + sea_scatter_irradiance.rgb * 0.16) * (dusk_catch * max(wp_foam, rw_foam) * (1.0 - 0.5 * wp.bowl_occlusion));
	}
	float far_ripple_tone = wind_ripple_tone(ripple, ocean_wind, foam);
	if (wp.swirl_weight > 0.0) {
		far_ripple_tone = mix(far_ripple_tone, wind_ripple_tone(wp.water_ripple_slope, wp.swirl_dir, foam), wp.swirl_weight);
	}
	emission = pigment * wp_foam_sky + mix(volume, reflection, fresnel) * (1.0 - foam) * far_ripple_tone;
	if (sea_reference_optics > 0.0) emission += transmission_tint * hill_transmission_tint(ray) * sea_reference_optics * sea_subsurface_radiance(macro_normal, -ray, shaded_crest_height, crest_compression,
			vec2(air, foam), anomaly, sun_through_wave(), squall, sea_wall_skylight / cloud_wall_light_carriers.z) * mix(1.0, 0.15, wp.bowl_occlusion * (1.0 - anomaly));
	if (rain_mask > 0.001) {
		vec3 mist_color = sea_rain_foot_mist_color(water_sky_fill(), sea_scatter_irradiance.rgb,
				sea_incident_solar_transmission(sun_through_wave()), aurora_ambient, sea_wall_skylight / cloud_wall_light_carriers.z);
		apply_sea_rain_foot_mist(rain_mask, dot(world_normal, -ray), foam, mist_color, pigment, emission);
	}
	blend_sea_horizon(ray, view_range, pigment, emission);
	emission += offshore_glint(ray, world_normal, foam, roughness) * mix(1.0, 0.08, wp.bowl_occlusion * (1.0 - anomaly));
	return max(max(fresh, wp_core), rw_core);
}

mat2 ocean_projected_footprint(vec3 view_position, mat3 view_to_coast, mat4 projection, vec2 viewport) {
	bool orthographic = projection[3][3] == 1.0;
	float depth = orthographic ? 1.0 : -view_position.z;
	vec2 pixel = 2.0 * depth / (abs(vec2(projection[0][0], projection[1][1])) * viewport);
	vec3 ray = view_to_coast * (orthographic ? vec3(0.0, 0.0, -1.0) : normalize(view_position));
	const float MIN_RAY_ELEVATION = 0.01;
	float vertical = max(abs(ray.y), MIN_RAY_ELEVATION) * (ray.y < 0.0 ? -1.0 : 1.0);
	vec2 horizontal = ray.xz / vertical;
	vec3 right = view_to_coast[0], up = view_to_coast[1];
	// Project adjacent rays onto the local water plane so neighbouring triangles share the same filter.
	return mat2(pixel.x * (right.xz - right.y * horizontal), pixel.y * (up.y * horizontal - up.xz));
}

HillMeshTangents ocean_mesh_tangents() {
	if (!hill_surface_active || (hill_projection.z == 0.0 && all(equal(hill_orbit_response, vec4(0.0)))))
		return HillMeshTangents(mesh_slopes, mesh_inverse_map, vec4(mesh_short.xyz, mesh_crests.z));
	return hill_mesh_tangents_projected(water_position.xz, mat2(hill_orbit_response.xy, hill_orbit_response.zw),
			hill_face.yz, hill_projection, mesh_slopes, mesh_inverse_map, mesh_short.xyz, mesh_crests.z);
}

float offshore_footprint_expansion(vec3 ray, vec2 slope) {
	const float MIN_FACING_COSINE = 0.10;
	const float MAX_EXPANSION = 3.0;
	// A pixel spans more water on a wave face that turns away from the eye.
	float facing = abs(dot(ray, normalize(sea_slope_vector(slope))));
	return clamp(abs(ray.y) / max(facing, MIN_FACING_COSINE), 1.0, MAX_EXPANSION);
}

vec4 resolve_crest_shading(vec2 parcel, vec3 ray, float optical_weight, vec2 wave_gains, mat3 wind_gains, vec2 swell_gradient,
		inout mat2 gradient, inout float pixel_m, out vec2 crest_slope, inout FftOpticalSlopes cache) {
	const float CREST_FOOTPRINT_PIXELS = 1.5;
	float height_scale = max(0.001, wave_scale);
	float height_m = crest_height * height_scale;
	vec4 crest = vec4(height_m, max(mesh_short.z, height_m), mesh_short.w, crest_compression);
	crest_slope = swell_gradient;
	if (optical_weight > 0.0) {
		float footprint = mix(1.0, CREST_FOOTPRINT_PIXELS, optical_weight);
		gradient *= footprint;
		pixel_m *= footprint;
		vec2 sampled_slope;
		crest = mix(crest, offshore_crest_form(parcel, pixel_m, wave_gains, wind_gains, sampled_slope, cache), optical_weight);
		crest_slope = mix(crest_slope, sampled_slope, optical_weight);
		float expansion = mix(1.0, offshore_footprint_expansion(ray, sampled_slope + hill_face.yz), optical_weight);
		gradient *= expansion;
		pixel_m *= expansion;
	}
	return vec4(crest.x / height_scale, crest.yzw);
}

struct VoyageDepthFace {
	vec3 normal;
	vec3 pigment;
	vec3 emission;
	float roughness;
	float glint_variance;
	float foam_core;
};

void apply_ocean_view_air(vec3 eye_m, vec3 sightline, float view_range, float view_range_km, float view_depth,
		inout vec3 pigment, inout float specular, inout vec3 emission) {
	const float km_per_metre = 0.001;
	const float minimum_view_depth_m = 0.01;
	if (maritime_visibility_profile.w > 0.0 && view_depth * km_per_metre > maritime_native_fog_km) {
		float native_end_km = maritime_native_fog_km * view_range / max(view_depth, minimum_view_depth_m);
		vec4 air = maritime_view_air(eye_m * km_per_metre, sightline, view_range_km, native_end_km);
		pigment *= air.a;
		specular *= air.a;
		emission = emission * air.a + air.rgb;
	}
}
