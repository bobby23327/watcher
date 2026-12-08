vec2 cloud_and_rain = sea_cloud_transmission_and_rain(world_surface);
	sea_sun_visibility = cloud_and_rain.x;
	float sea_rain_mask = cloud_and_rain.y;
	sea_wall_skylight = wall_sky_transmission(world_surface.xz * 0.001);
	vec3 voyage_normal = far_weight > 0.0 ? normalize(model * sea_slope_vector(surface_gradient + offshore_face.xy)) : geometric_normal;
	mat2 foam_grad = mat2(mix(parcel_dx, offshore_grad[0], optical_weight), mix(parcel_dy, offshore_grad[1], optical_weight));
	VoyageDepthFace deep;
	// Keeping one call site avoids compiling the same deep-water shading into both LOD branches.
	if (!macro_surface && far_weight > 0.0) {
		deep.foam_core = shade_voyage_depth(sightline, voyage_normal, swell_gradient, view_range, macro_variance,
				vec2(offshore_film_coverage, offshore_bubble_cloud),
				foam_grad, mat3(VIEW_MATRIX), capillary_gain, transmission_tint, column_m, sea_rain_mask, wp_opt, rw_opt,
				deep.normal, deep.pigment, deep.emission, deep.roughness, deep.glint_variance);
	}
