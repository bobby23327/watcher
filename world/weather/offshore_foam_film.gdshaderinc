#include "res://world/weather/offshore_foam_sampling.gdshaderinc"
#include "res://world/weather/foam_patch_flow.gdshaderinc"
uniform sampler2D offshore_foam_density : repeat_enable, filter_linear_mipmap_anisotropic;
uniform float offshore_foam_reference_mix : hint_range(0.0, 1.0) = 1.0;

const float OFFSHORE_FILM_GAIN = 0.36;
const vec2 OFFSHORE_FAIR_WAVE_GATE = vec2(0.36, 0.78);
const vec2 OFFSHORE_SQUALL_WAVE_GATE = vec2(0.24, 0.62);
const vec2 OFFSHORE_FILM_ACTIVE_RANGE = vec2(0.10, 0.32);
const vec2 OFFSHORE_FILM_EDGE_UV = vec2(0.43, 0.50);
const vec2 OFFSHORE_FILM_FILTER_M = vec2(0.08, 0.40);
const float OFFSHORE_FILM_MEAN_WALL = 0.469;
const float WIND_WEB_TILE_M = 7.2;
const float REFERENCE_WEB_TILE_M = 3.2;
const float REFERENCE_WALL_FLOOR = 0.43245;
const float REFERENCE_WALL_GAIN = 2.25;
const float RESIDUAL_TILE_RATIO = 0.40;

float offshore_wall_density(vec2 p, mat2 grad) {
	float wall = 0.0;
	if (offshore_foam_reference_mix < 1.0) {
		float web = textureGrad(wind_sea_detail, p / WIND_WEB_TILE_M,
				grad[0] / WIND_WEB_TILE_M, grad[1] / WIND_WEB_TILE_M).b;
		wall = (1.0 - offshore_foam_reference_mix) * web;
	}
	if (offshore_foam_reference_mix > 0.0) {
		float web = textureGrad(offshore_foam_density, p / REFERENCE_WEB_TILE_M,
				grad[0] / REFERENCE_WEB_TILE_M, grad[1] / REFERENCE_WEB_TILE_M).r;
		// Match the mean wall coverage of the existing wind-sea tile before comparing the two patterns.
		wall += offshore_foam_reference_mix * clamp((web - REFERENCE_WALL_FLOOR) * REFERENCE_WALL_GAIN, 0.0, 1.0);
	}
	return wall;
}

float offshore_raft_weight(vec2 parcel, mat2 gradient) {
	const vec2 PATCH_UV_PER_M = vec2(0.034, 0.049);
	float wet = textureGrad(breakup, parcel * PATCH_UV_PER_M, gradient[0] * PATCH_UV_PER_M, gradient[1] * PATCH_UV_PER_M).r;
	return smoothstep(0.28, 0.59, wet);
}

float offshore_patch_wall(vec2 point, mat2 gradient, float raft, float tile_ratio) {
	float wall = offshore_wall_density(point / tile_ratio, gradient * (1.0 / tile_ratio));
	// Thicker rims survive in draining water, while gathered bubbles meet across wider walls.
	float drained = 0.32 * wall * wall * wall;
	float gathered = min(1.0, wall * (2.28 - 1.28 * wall));
	return mix(drained, gathered, raft);
}

float offshore_foam_pattern(vec2 parcel, mat2 gradient, float pixel_m, float fresh) {
	vec2 resolved = 1.0 - smoothstep(vec2(OFFSHORE_FILM_FILTER_M.x), vec2(OFFSHORE_FILM_FILTER_M.y),
			vec2(pixel_m / RESIDUAL_TILE_RATIO, pixel_m));
	vec2 weights = resolved * vec2(1.0 - fresh, fresh);
	if (max(weights.x, weights.y) <= 0.0) return OFFSHORE_FILM_MEAN_WALL;
	vec2 drifting = parcel - PRIMARY_WEB_DRIFT_MPS * wave_clock;
	FoamPatch patch = foam_patch_at(drifting);
	mat2 grad = patch.tangent * gradient;
	float raft = offshore_raft_weight(patch.point, grad);
	float wall = OFFSHORE_FILM_MEAN_WALL;
	if (weights.x > 0.0) {
		wall += weights.x * (offshore_patch_wall(patch.point, grad, raft, RESIDUAL_TILE_RATIO) - OFFSHORE_FILM_MEAN_WALL);
	}
	if (weights.y > 0.0) {
		wall += weights.y * (offshore_patch_wall(patch.point, grad, raft, 1.0) - OFFSHORE_FILM_MEAN_WALL);
	}
	return wall;
}

vec2 offshore_film_state(vec2 p, vec2 parcel, float column_m) {
	vec4 outer = offshore_foam_domain.w > 0.0 ? offshore_foam_domain : offshore_foam_near_domain;
	if (outer.w <= 0.0 || column_m <= 0.04) return vec2(0.0);
	vec2 centered = (p - outer.xy) * outer.z;
	float edge = max(abs(centered.x), abs(centered.y));
	if (edge >= OFFSHORE_FILM_EDGE_UV.y) return vec2(0.0);
	vec3 state = offshore_history_layers(p, parcel, centered + 0.5);
	// Suppress faint decaying offshore wisps before they smear into blurry grey patches, keeping hull contact crisp.
	vec2 wave_gate = mix(OFFSHORE_FAIR_WAVE_GATE, OFFSHORE_SQUALL_WAVE_GATE, squall);
	float wave = smoothstep(wave_gate.x, wave_gate.y, state.x)
			* smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, column_m);
	float contact = state.z * smoothstep(0.04, 0.30, column_m);
	float film = max(OFFSHORE_FILM_GAIN * wave, 0.65 * contact);
	float fresh = smoothstep(0.10, 0.75, max(state.y, contact));
	float fade = 1.0 - smoothstep(OFFSHORE_FILM_EDGE_UV.x, OFFSHORE_FILM_EDGE_UV.y, edge);
	return vec2(film * fade, fresh);
}

float offshore_surface_film(vec2 p, vec2 parcel, mat2 parcel_grad, float pixel_m, float column_m, float crest) {
	if (anomaly >= 1.0) return 0.0;
	vec2 film = offshore_film_state(p, parcel, column_m);
	float density = max(film.x, crest);
	if (density <= MIN_VISIBLE_FOAM_FILM) return 0.0;
	float fresh = (film.x * film.y + crest) / (film.x + crest);
	float wall = offshore_foam_pattern(parcel, parcel_grad, pixel_m, fresh);
	float active = smoothstep(OFFSHORE_FILM_ACTIVE_RANGE.x, OFFSHORE_FILM_ACTIVE_RANGE.y, density);
	float threshold = mix(0.84, 0.24, smoothstep(OFFSHORE_FILM_ACTIVE_RANGE.x, 0.65, density));
	float far_mean = smoothstep(OFFSHORE_FILM_FILTER_M.x, OFFSHORE_FILM_FILTER_M.y, pixel_m);
	float width = mix(0.085, 0.26, far_mean);
	float lace = smoothstep(threshold - width, threshold + width, wall);
	float resolved_cover = active * lace * mix(0.46, 0.94, smoothstep(0.16, 0.72, density));
	float far_cover = active * active * density * wall;
	float cover = mix(resolved_cover, far_cover, far_mean);
	return cover * whitecap_strength * (1.0 - anomaly);
}
