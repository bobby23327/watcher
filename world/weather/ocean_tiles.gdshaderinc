uniform vec2 ocean_tile_blend[11];

struct OceanTileVertex {
	vec2 source;
	vec2 parent_first;
	vec2 parent_second;
	float span;
	float blend;
	bool has_midpoint;
};

OceanTileVertex ocean_tile_vertex(vec2 vertex, vec4 tile) {
	// Instance coordinates are integers in the finest sea lattice, so neighbouring tiles
	// and even vertices at different levels compute the same chart coordinate.
	vec2 index = tile.xy + vertex * tile.z;
	OceanTileVertex sample;
	sample.source = index * swell_grid_cell_m;
	sample.span = tile.z * swell_grid_cell_m;
	sample.blend = 0.0;
	int level = int(tile.w) - 1;
	if (level < 11) {
		vec2 distance_m = abs(sample.source - voyage_grid_center);
		vec2 band = ocean_tile_blend[level];
		sample.blend = smoothstep(band.x, band.y, max(distance_m.x, distance_m.y));
	}
	vec2 odd = mod(vertex, 2.0);
	vec2 diagonal = vec2(odd.x, odd.x == 0.0 ? odd.y : -odd.y) * tile.z;
	sample.parent_first = (index - diagonal) * swell_grid_cell_m;
	sample.parent_second = (index + diagonal) * swell_grid_cell_m;
	sample.has_midpoint = odd.x + odd.y > 0.0;
	return sample;
}

float ocean_tile_orbit_pitch(float span) {
	return max(swell_grid_cell_m, 0.5 * span);
}

int ocean_tile_sample_count(OceanTileVertex tile) {
	int fine = tile.blend < 1.0 ? 1 : 0;
	int coarse = tile.blend <= 0.0 ? 0 : (tile.has_midpoint ? 2 : 1);
	return fine + coarse;
}

vec4 ocean_tile_sample_at(OceanTileVertex tile, int index, int count) {
	int fine = tile.blend < 1.0 ? 1 : 0;
	if (index < fine) return vec4(tile.source, tile.span, 1.0);
	vec2 source = index == fine ? tile.parent_first : tile.parent_second;
	int coarse = count - fine;
	// Normalize the accumulated weights at each step. A fine sample and two parent
	// endpoints end with shares 1 - blend, blend / 2 and blend / 2.
	float weight = index == 0 ? 1.0 : (fine == 0 ? 0.5 : tile.blend / (float(coarse) - float(coarse - index) * tile.blend));
	return vec4(source, 2.0 * tile.span, weight);
}
