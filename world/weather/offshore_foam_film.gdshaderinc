uniform sampler2D offshore_foam_history : hint_default_black, repeat_disable, filter_linear;
uniform vec4 offshore_foam_domain = vec4(0.0); // Coast-space center, inverse width, active.
uniform sampler2D offshore_foam_density : repeat_enable, filter_linear_mipmap_anisotropic;
uniform float offshore_foam_reference_mix : hint_range(0.0, 1.0) = 1.0;

const float OFFSHORE_FILM_GAIN = 0.42;
const vec2 OFFSHORE_FILM_EDGE_UV = vec2(0.43, 0.50);
const vec2 OFFSHORE_FILM_FILTER_M = vec2(0.08, 0.40);
const float OFFSHORE_FILM_MEAN_WALL = 0.469;
const float WIND_WEB_TILE_M = 7.2;
const float REFERENCE_WEB_TILE_M = 3.2;
const float REFERENCE_WALL_FLOOR = 0.43245;
const float REFERENCE_WALL_GAIN = 2.25;

float offshore_film_wall(vec2 parcel, mat2 gradient, float pixel_m) {
	float resolved = 1.0 - smoothstep(OFFSHORE_FILM_FILTER_M.x, OFFSHORE_FILM_FILTER_M.y, pixel_m);
	if (resolved <= 0.0) return OFFSHORE_FILM_MEAN_WALL;
	vec2 p = parcel - PRIMARY_WEB_DRIFT_MPS * wave_clock;
	float wall = 0.0;
	if (offshore_foam_reference_mix < 1.0) {
		float web = textureGrad(wind_sea_detail, p / WIND_WEB_TILE_M,
				gradient[0] / WIND_WEB_TILE_M, gradient[1] / WIND_WEB_TILE_M).b;
		wall = (1.0 - offshore_foam_reference_mix) * web;
	}
	if (offshore_foam_reference_mix > 0.0) {
		float web = textureGrad(offshore_foam_density, p / REFERENCE_WEB_TILE_M,
				gradient[0] / REFERENCE_WEB_TILE_M, gradient[1] / REFERENCE_WEB_TILE_M).r;
		// Match the mean wall coverage of the existing wind-sea tile before comparing the two patterns.
		wall += offshore_foam_reference_mix * clamp((web - REFERENCE_WALL_FLOOR) * REFERENCE_WALL_GAIN, 0.0, 1.0);
	}
	return mix(OFFSHORE_FILM_MEAN_WALL, wall, resolved);
}

float offshore_surface_film(vec2 surface_xz, vec2 parcel, mat2 parcel_grad, float pixel_m, float column_m) {
	if (offshore_foam_domain.w <= 0.0 || anomaly >= 1.0 || column_m <= OFFSHORE_WHITECAP_DEPTH_M.x) return 0.0;
	vec2 centered = (surface_xz - offshore_foam_domain.xy) * offshore_foam_domain.z;
	float edge = max(abs(centered.x), abs(centered.y));
	if (edge >= OFFSHORE_FILM_EDGE_UV.y) return 0.0;
	float density = textureLod(offshore_foam_history, centered + 0.5, 0.0).r;
	if (density <= MIN_VISIBLE_FOAM_FILM) return 0.0;
	float deep = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, column_m);
	float fade = 1.0 - smoothstep(OFFSHORE_FILM_EDGE_UV.x, OFFSHORE_FILM_EDGE_UV.y, edge);
	float film = OFFSHORE_FILM_GAIN * density * offshore_film_wall(parcel, parcel_grad, pixel_m);
	return film * fade * deep * offshore_foam_domain.w * whitecap_strength * (1.0 - anomaly);
}
