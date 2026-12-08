#include "res://world/weather/offshore_foam_sampling.gdshaderinc"
#include "res://world/weather/foam_patch_flow.gdshaderinc"
uniform sampler2D offshore_foam_density : repeat_enable, filter_linear_mipmap_anisotropic;
uniform float offshore_foam_reference_mix : hint_range(0.0, 1.0) = 1.0;

const vec2 OFFSHORE_FILM_GAIN_RANGE = vec2(0.56, 0.82);
const vec2 OFFSHORE_FAIR_WAVE_GATE = vec2(0.17, 0.62);
const vec2 OFFSHORE_ENERGETIC_WAVE_GATE = vec2(0.04, 0.48);
const vec2 OFFSHORE_FAIR_BUBBLE_GATE = vec2(0.20, 0.65);
const vec2 OFFSHORE_ENERGETIC_BUBBLE_GATE = vec2(0.025, 0.44);
const vec2 OFFSHORE_ENERGY_WAVE_SCALE = vec2(1.30, 2.50);
const vec2 OFFSHORE_FILM_ACTIVE_RANGE = vec2(0.045, 0.24);
const vec2 OFFSHORE_FILM_EDGE_UV = vec2(0.43, 0.50);
const vec2 OFFSHORE_FILM_FILTER_M = vec2(0.08, 0.42);
const vec2 OFFSHORE_MESO_FILTER_M = vec2(1.8, 3.6);
const float OFFSHORE_FILM_MEAN_WALL = 0.469;
const float WIND_WEB_TILE_M = 7.2;
const float REFERENCE_WEB_TILE_M = 3.2;
const float REFERENCE_WALL_FLOOR = 0.43245;
const float REFERENCE_WALL_GAIN = 2.25;
const float RESIDUAL_TILE_RATIO = 0.40;
const vec2 MESO_VEIN_TILE_M = vec2(13.5, 4.8);
const vec2 MESO_BREAKUP_TILE_M = vec2(24.0, 10.0);
const float MESO_LACE_DRIFT_MPS = 0.14;
const float MESO_FALLBACK_TILE_SCALE = REFERENCE_WEB_TILE_M / WIND_WEB_TILE_M;

struct OffshoreFilmState {
	float surface;
	float fresh;
	float subsurface;
};

mat2 offshore_wind_basis() {
	// Rows project chart coordinates onto along-wind (.x) and cross-wind (.y) axes without external includes.
	vec2 wind = normalize(ocean_wind);
	return mat2(vec2(wind.x, -wind.y), vec2(wind.y, wind.x));
}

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

float offshore_vein_density(vec2 uv, vec2 dx, vec2 dy) {
	float wall = 0.0;
	if (offshore_foam_reference_mix < 1.0) {
		float web = textureGrad(wind_sea_detail, uv * MESO_FALLBACK_TILE_SCALE,
				dx * MESO_FALLBACK_TILE_SCALE, dy * MESO_FALLBACK_TILE_SCALE).b;
		wall = (1.0 - offshore_foam_reference_mix) * web;
	}
	if (offshore_foam_reference_mix > 0.0) {
		float web = textureGrad(offshore_foam_density, uv, dx, dy).r;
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

float offshore_meso_breakup(vec2 axes, mat2 wind_grad) {
	vec2 uv = axes / MESO_BREAKUP_TILE_M;
	// Subtle cross-wind meander keeps wind-aligned foam rivers organic instead of straight stripes.
	uv.y += 0.09 * sin(TAU * (uv.x * 0.70 + 0.19 * uv.y));
	return textureGrad(breakup, uv, wind_grad[0] / MESO_BREAKUP_TILE_M, wind_grad[1] / MESO_BREAKUP_TILE_M).r;
}

float offshore_meso_wall(vec2 axes, mat2 wind_grad, float macro) {
	vec2 warp = vec2(0.24 * (macro - 0.5), 0.34 * (macro - 0.5) + 0.07 * sin(axes.x * 0.21 + 3.1 * macro));
	vec2 uv = axes / MESO_VEIN_TILE_M + warp;
	float vein = offshore_vein_density(uv, wind_grad[0] / MESO_VEIN_TILE_M, wind_grad[1] / MESO_VEIN_TILE_M);
	float macro_raft = smoothstep(0.22, 0.74, macro);
	float drained = 0.28 * vein * vein;
	// Reinforce streamer ridges so wind-sheared lacy ribbons stay distinct even as fine veins mipmap in the distance.
	float gathered = min(1.0, vein * (2.25 - 1.25 * vein) + 0.24 * macro_raft * macro_raft);
	return mix(drained, gathered, macro_raft);
}

OffshoreFilmState offshore_film_state(vec2 p, vec2 parcel, float column_m) {
	vec4 outer = offshore_foam_domain.w > 0.0 ? offshore_foam_domain : offshore_foam_near_domain;
	if (outer.w <= 0.0 || column_m <= 0.04 || (!offshore_contact_active && column_m <= OFFSHORE_WHITECAP_DEPTH_M.x))
		return OffshoreFilmState(0.0, 0.0, 0.0);
	vec2 centered = (p - outer.xy) * outer.z;
	float edge = max(abs(centered.x), abs(centered.y));
	if (edge >= OFFSHORE_FILM_EDGE_UV.y) return OffshoreFilmState(0.0, 0.0, 0.0);
	vec3 state = offshore_history_layers(p, parcel, centered + 0.5);
	float depth_fade = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, column_m);
	float sea_energy = clamp(max(squall * 0.85, smoothstep(OFFSHORE_ENERGY_WAVE_SCALE.x, OFFSHORE_ENERGY_WAVE_SCALE.y, wave_scale)), 0.0, 1.0);
	vec2 wave_gate = mix(OFFSHORE_FAIR_WAVE_GATE, OFFSHORE_ENERGETIC_WAVE_GATE, sea_energy);
	// Linearly rescale wave concentration above the visibility floor to avoid double-smoothstepping trailing foam rivers.
	float wave = clamp((state.x - wave_gate.x) / (wave_gate.y - wave_gate.x), 0.0, 1.0) * depth_fade;
	float contact = state.z * smoothstep(0.04, 0.30, column_m);
	float film_gain = mix(OFFSHORE_FILM_GAIN_RANGE.x, OFFSHORE_FILM_GAIN_RANGE.y, sea_energy);
	float surface = max(film_gain * wave, 0.65 * contact);
	float fresh = smoothstep(0.10, 0.75, max(state.y, contact));
	vec2 bubble_gate = mix(OFFSHORE_FAIR_BUBBLE_GATE, OFFSHORE_ENERGETIC_BUBBLE_GATE, sea_energy);
	float bubble_wave = smoothstep(bubble_gate.x, bubble_gate.y, state.x) * depth_fade * mix(0.28, 1.0, sea_energy);
	float subsurface = max(bubble_wave, 0.45 * contact);
	float fade = 1.0 - smoothstep(OFFSHORE_FILM_EDGE_UV.x, OFFSHORE_FILM_EDGE_UV.y, edge);
	return OffshoreFilmState(surface * fade, fresh, subsurface * fade);
}

float offshore_surface_cover(vec2 parcel, mat2 parcel_grad, vec2 axes, mat2 wind_grad,
		float pixel_m, float density, float fresh, float macro, float far_unresolved) {
	float active = smoothstep(OFFSHORE_FILM_ACTIVE_RANGE.x, OFFSHORE_FILM_ACTIVE_RANGE.y, density);
	if (far_unresolved >= 1.0) return active * active * density * OFFSHORE_FILM_MEAN_WALL;
	float fine_wall = offshore_foam_pattern(parcel, parcel_grad, pixel_m, fresh);
	float meso_onset = mix(0.06, 0.12, fresh);
	float meso_full = mix(0.22, OFFSHORE_FILM_FILTER_M.y, fresh);
	float meso_weight = smoothstep(meso_onset, meso_full, pixel_m) * (1.0 - far_unresolved);
	float meso_wall = meso_weight > 0.0 ? offshore_meso_wall(axes, wind_grad, macro) : OFFSHORE_FILM_MEAN_WALL;
	// Replace Scale 1's constant far mean with wind-stretched meso veins so 1.25 m history cells break into organic rivers.
	float wall = clamp(mix(OFFSHORE_FILM_MEAN_WALL, meso_wall, meso_weight) + (fine_wall - OFFSHORE_FILM_MEAN_WALL), 0.0, 1.0);
	float density_ramp = clamp((density - OFFSHORE_FILM_ACTIVE_RANGE.x) / (0.72 - OFFSHORE_FILM_ACTIVE_RANGE.x), 0.0, 1.0);
	// Preserve dark water cells inside dense trailing foam so oil-paint filtering reads reticulated lace instead of snowbanks.
	float threshold = mix(0.86, 0.28, density_ramp);
	float meso_blend = smoothstep(OFFSHORE_FILM_FILTER_M.x, OFFSHORE_FILM_FILTER_M.y, pixel_m);
	float width = mix(mix(0.08, 0.13, meso_blend), 0.26, far_unresolved);
	float lace = smoothstep(threshold - width, threshold + width, wall);
	float resolved_cover = active * lace * mix(0.36, 0.90, smoothstep(0.14, 0.74, density));
	float far_cover = active * active * density * wall;
	return mix(resolved_cover, far_cover, far_unresolved);
}

vec2 offshore_surface_foam_layers(vec2 p, vec2 parcel, mat2 parcel_grad, float pixel_m, float column_m, float crest) {
	if (anomaly >= 1.0 || whitecap_strength == 0.0) return vec2(0.0);
	OffshoreFilmState film = offshore_film_state(p, parcel, column_m);
	float density = max(film.surface, crest);
	float bubble_envelope = max(film.subsurface, 0.65 * crest);
	if (max(density, bubble_envelope) <= MIN_VISIBLE_FOAM_FILM) return vec2(0.0);
	mat2 wind_basis = offshore_wind_basis();
	vec2 axes = wind_basis * parcel;
	axes.x -= MESO_LACE_DRIFT_MPS * wave_clock;
	mat2 wind_grad = wind_basis * parcel_grad;
	float far_unresolved = smoothstep(OFFSHORE_MESO_FILTER_M.x, OFFSHORE_MESO_FILTER_M.y, pixel_m);
	float macro = far_unresolved < 1.0 ? mix(offshore_meso_breakup(axes, wind_grad), 0.5, far_unresolved) : 0.5;
	float surface = 0.0;
	if (density > MIN_VISIBLE_FOAM_FILM) {
		float fresh = (film.surface * film.fresh + crest) / (film.surface + crest);
		surface = offshore_surface_cover(parcel, parcel_grad, axes, wind_grad, pixel_m, density, fresh, macro, far_unresolved);
	}
	float bubble_cloud = bubble_envelope * mix(0.42, 1.0, smoothstep(0.20, 0.76, macro));
	float visibility = whitecap_strength * (1.0 - anomaly);
	return clamp(vec2(surface, bubble_cloud) * visibility, vec2(0.0), vec2(1.0));
}

float offshore_surface_film(vec2 p, vec2 parcel, mat2 parcel_grad, float pixel_m, float column_m, float crest) {
	return offshore_surface_foam_layers(p, parcel, parcel_grad, pixel_m, column_m, crest).x;
}
