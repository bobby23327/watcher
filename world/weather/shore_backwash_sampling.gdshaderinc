#ifndef SHORE_BACKWASH_SAMPLING
#define SHORE_BACKWASH_SAMPLING

vec2 shore_backwash_sample(sampler2D field, vec4 grid, float blend, vec2 point) {
	vec2 uv = point * grid.xy + grid.zw;
	if (grid.x <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) return vec2(0.0);
	vec4 snapshots = textureLod(field, uv, 0.0);
	return mix(snapshots.rg, snapshots.ba, blend);
}

float backwash_lift(vec2 held, float incident_y) {
	// Both spatial and temporal filtering operate on coverage-premultiplied local elevations.
	return max(0.0, held.x - incident_y * held.y);
}

float resolved_backwash_height(sampler2D field, vec4 grid, float blend, vec2 point, float incident_y) {
	return incident_y + backwash_lift(shore_backwash_sample(field, grid, blend, point), incident_y);
}
#endif
