float crossed_ridge_scatter(mat2 mapping) {
	if (cross_sea_primary.w <= 0.0) return 0.0;
	vec2 a = normalize(cross_sea_primary.xy);
	vec2 b = normalize(cross_sea_secondary.xy);
	// Total area compression picks out intersections. Directional compression also follows each transmitted ridge.
	float compression = 1.0 - min(dot(a, mapping * a), dot(b, mapping * b));
	const vec2 RIDGE_COMPRESSION = vec2(0.034, 0.092);
	return smoothstep(RIDGE_COMPRESSION.x, RIDGE_COMPRESSION.y, compression) * smoothstep(0.0, 0.6, cross_sea_primary.w);
}

float offshore_swell_transmission(vec2 parcel) {
	vec2 uv = (parcel - swell_shelter_domain.xy) * swell_shelter_domain.zw;
	if (swell_shelter_domain.z <= 0.0 || any(notEqual(uv, clamp(uv, vec2(0.0), vec2(1.0))))) return 1.0;
	return swell_transmission(uv);
}

#include "res://world/weather/sea_wave_lighting.gdshaderinc"

vec4 offshore_mesh_amplitudes(vec2 parcel, float span) {
	if (anomaly >= 1.0 || hill_macro_only()) return vec4(0.0);
	vec4 original = span * fft_peak_wavenumbers();
	float frequency = hill_fft_frequency();
	vec4 phase = original * vec4(1.0, vec3(frequency));
	vec4 missing = smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, phase);
	if (frequency != 1.0) missing = mix(smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, original),
			missing, hill_wave_control_mask(parcel).x);
	vec4 amplitude = missing * fft_band_gains();
	if (amplitude.x > 0.0) amplitude.x *= offshore_swell_transmission(parcel);
	return amplitude;
}

vec2 vertex_ripple_exposure(vec2 source) {
	float exposure = local_wind_exposure(source, ripple_headings.zw);
	return vec2(ripple_blend < 1.0 ? local_wind_exposure(source, ripple_headings.xy) : exposure, exposure);
}

vec3 vertex_height_and_mean_slope(vec3 displaced, float attenuation) {
	vec3 surface = tide_mean_surface(displaced.xz, attenuation);
	surface.x += displaced.y;
	float wall_d = rock_section(displaced.xz, surface.x).x;
	surface.x += attenuation * rock_climb(displaced.xz, wall_d, wave_clock);
	return surface;
}

struct OceanVertex {
	vec4 position_and_drop;
	vec4 slopes;
	vec4 inverse_map;
	vec4 crests;
	vec4 short_form;
	vec4 hill_projection;
	vec4 orbit;
	vec4 orbit_response;
	vec4 drift_exposure;
	vec4 slope_amplitudes;
	vec4 hill;
	vec2 wave_light;
};

float ocean_vertex_drop(vec2 displaced) {
	if (!maritime_far_sea_enabled) return 0.0;
	return 1000.0 * maritime_sea_drop_km(length(displaced - voyage_grid_center) * 0.001);
}

OceanVertex sample_ocean_vertex(vec2 source, float span, float orbit_pitch) {
	vec3 displacement;
	vec2 gradient;
	vec3 short_form;
	vec4 band_curvature;
	mat2 mapping;
	vec4 hill;
	vec3 projection;
	vec2 raw_orbit;
	mat2 unrestricted_mapping;
	float whirlpool_height;
	mat2 orbit_response;
	float attenuation = sample_mesh_hill_orbits(source, span, orbit_pitch, wave_clock, displacement,
			gradient, mapping, short_form, hill, projection, band_curvature, raw_orbit, unrestricted_mapping,
			whirlpool_height, orbit_response);
	vec2 wave_light = sea_wave_lighting(source, displacement.y - whirlpool_height - short_form.z,
			attenuation * projection.z, span, band_curvature.xy, hill);
	vec2 spectral_gradient = gradient;
	float local_crest = apply_local_surface(source, attenuation, wave_clock, mapping, displacement, gradient);
	vec3 position = vec3(source.x, 0.0, source.y) + displacement;
	vec3 offshore = vertex_height_and_mean_slope(position, attenuation);
	position.y = offshore.x;
	vec2 drift = transpose(wind_frame(normalize(foam_drift_heading))) * shoal_current(position.xz);
	mat2 to_world_slope = mat2(ocean_world_gradient(mapping, vec2(1, 0)), ocean_world_gradient(mapping, vec2(0, 1)));
	vec4 slopes = vec4(to_world_slope * (gradient - hill.yz), to_world_slope * gradient + offshore.yz);
	vec4 crests = vec4((displacement.y - whirlpool_height - hill.x) / max(0.001, wave_scale), local_crest,
			1.0 - determinant(unrestricted_mapping), crossed_ridge_scatter(unrestricted_mapping));
	return OceanVertex(vec4(position, ocean_vertex_drop(position.xz)), slopes, vec4(to_world_slope[0], to_world_slope[1]),
			crests, vec4(to_world_slope * short_form.xy, short_form.z, dot(band_curvature, CREST_CURVATURE_BAND_WEIGHT)),
			vec4(to_world_slope * (gradient - spectral_gradient) + offshore.yz, projection.xy),
			vec4(displacement.xz, raw_orbit), vec4(orbit_response[0], orbit_response[1]),
			vec4(drift, vertex_ripple_exposure(source)),
			offshore_mesh_amplitudes(source, span) * projection.z, hill, wave_light);
}

OceanVertex mix_ocean_vertex(OceanVertex a, OceanVertex b, float weight) {
	return OceanVertex(mix(a.position_and_drop, b.position_and_drop, weight), mix(a.slopes, b.slopes, weight),
			mix(a.inverse_map, b.inverse_map, weight), mix(a.crests, b.crests, weight), mix(a.short_form, b.short_form, weight),
			mix(a.hill_projection, b.hill_projection, weight), mix(a.orbit, b.orbit, weight),
			mix(a.orbit_response, b.orbit_response, weight),
			mix(a.drift_exposure, b.drift_exposure, weight), mix(a.slope_amplitudes, b.slope_amplitudes, weight),
			mix(a.hill, b.hill, weight), mix(a.wave_light, b.wave_light, weight));
}

OceanVertex resolve_ocean_vertex(OceanTileVertex tile, bool tiled) {
	// All support points are chart vertices. The midpoints of the parent's edges reproduce
	// exactly its two triangles at a tile switch, including orbital travel and shading.
	int count = ocean_tile_sample_count(tile);
	OceanVertex value;
	for (int i = 0; i < count; i++) {
		vec4 point = ocean_tile_sample_at(tile, i, count);
		float limit_pitch = tiled ? ocean_tile_orbit_pitch(point.z) : 0.0;
		OceanVertex sample = sample_ocean_vertex(point.xy, point.z, limit_pitch);
		if (i == 0) value = sample;
		else value = mix_ocean_vertex(value, sample, point.w);
	}
	return value;
}

bool skip_ocean_vertex(vec3 position, vec4 instance_data, mat4 local_to_clip, out OceanTileVertex tile) {
	bool tiled = instance_data.w >= 1.0;
	bool skip;
	if (tiled) {
		tile = ocean_tile_vertex(position.xz, instance_data);
		skip = ocean_surface_outside_view(tile.source, tile.span * (tile.blend > 0.0 ? 2.0 : 1.0), local_to_clip);
	} else {
		tile = OceanTileVertex(swell_grid_source(position.xz), vec2(0.0), vec2(0.0),
				swell_grid_span(max(abs(position.x), abs(position.z))), 0.0, false);
		skip = ocean_grid_outside_view(position.xz, tile.source, local_to_clip);
	}
	return skip;
}

vec3 ocean_world_vertex(mat4 model, vec3 position) {
	return (model * vec4(position, 1.0)).xyz;
}
