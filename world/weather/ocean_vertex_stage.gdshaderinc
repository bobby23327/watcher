OceanTileVertex tile;
bool skip = skip_ocean_vertex(VERTEX, INSTANCE_CUSTOM, PROJECTION_MATRIX * MODELVIEW_MATRIX, tile);
OceanVertex surface;
if (skip) {
	VERTEX = vec3(tile.source.x, u_TideLevel - ocean_vertex_drop(tile.source), tile.source.y);
	hill_face = vec4(0.0);
	hill_orbit_response = vec4(0.0);
	wave_sun_visibility = 1.0;
	wave_sky_visibility = 1.0;
} else {
	surface = resolve_ocean_vertex(tile, INSTANCE_CUSTOM.w >= 1.0);
	water_position_and_sun = vec4(surface.position_and_drop.xyz, surface.wave_light.x);
	wave_sky_visibility = surface.wave_light.y;
	mesh_slopes = surface.slopes;
	mesh_inverse_map = surface.inverse_map;
	mesh_crests = surface.crests;
	mesh_short = surface.short_form;
	hill_projection = surface.hill_projection;
	mesh_orbit = surface.orbit;
	hill_orbit_response = surface.orbit_response;
	drift_and_exposure = surface.drift_exposure;
	offshore_slope_amplitudes = surface.slope_amplitudes;
	hill_face = surface.hill;
	NORMAL = normalize(vec3(-mesh_slopes.z, 1.0, -mesh_slopes.w));
}
