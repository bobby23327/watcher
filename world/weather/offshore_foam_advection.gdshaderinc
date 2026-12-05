uniform sampler2D previous_foam : hint_default_transparent, repeat_disable, filter_linear;
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform float step_seconds = 0.0;
uniform float anomaly = 0.0;

vec2 offshore_history_uv(vec2 p, vec4 domain) {
	return (p - domain.xy) * domain.z + 0.5;
}

bool offshore_history_contains(vec2 uv, vec2 margin) {
	return all(greaterThanEqual(uv, margin)) && all(lessThanEqual(uv, 1.0 - margin));
}

bool offshore_history_connected(vec2 point, vec2 previous_point) {
	if (!voyage_obstacle_active()) return true;
	const float MAX_SOLID_COVER = 0.65;
	return voyage_solid_cover(voyage_obstacle_at(previous_point)) < MAX_SOLID_COVER
			&& voyage_solid_cover(voyage_obstacle_at((point + previous_point) * 0.5)) < MAX_SOLID_COVER;
}

bool offshore_previous_uv(vec2 p, vec2 parcel, vec2 drift, vec2 margin, sampler2D old_orbits, vec4 old_domain, out vec2 back) {
	back = vec2(0.0);
	if (old_domain.w <= 0.0) return false;
	vec2 parcel_uv = offshore_history_uv(parcel, old_domain);
	if (!offshore_history_contains(offshore_history_uv(p, old_domain), margin) || !offshore_history_contains(parcel_uv, margin)) return false;
	// G/B are the forward orbit on the undisplaced grid at the previous publication, across FFT snapshot boundaries.
	vec2 orbit = textureLod(old_orbits, parcel_uv, 0.0).gb;
	vec2 previous_point = parcel + orbit - drift;
	back = offshore_history_uv(previous_point, old_domain);
	return offshore_history_contains(back, margin) && offshore_history_connected(p, previous_point);
}

float offshore_erosion(vec2 parcel, float cell_m) {
	const float NOISE_TILE_M = 18.0;
	float lod = log2(max(1.0, float(textureSize(breakup, 0).x) * cell_m / NOISE_TILE_M));
	return textureLod(breakup, parcel / NOISE_TILE_M, lod).r;
}

float integrate_offshore_film(float concentration, float supply, float loss) {
	float rate = supply + loss;
	return mix(supply / rate, concentration, exp(-rate * step_seconds));
}
