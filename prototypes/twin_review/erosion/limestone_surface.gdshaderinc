uniform vec4 weathered_limestone : source_color = vec4(0.55, 0.565, 0.545, 1.0);
uniform vec4 pale_beds : source_color = vec4(0.71, 0.695, 0.635, 1.0);
uniform vec4 marl : source_color = vec4(0.425, 0.45, 0.435, 1.0);
uniform vec4 ledge_turf : source_color = vec4(0.39, 0.44, 0.31, 1.0);
uniform sampler2D grain_pigment : repeat_enable, filter_linear_mipmap_anisotropic;
instance uniform float trail_wear : hint_range(0.0, 1.0) = 0.0;

varying vec3 rock_position;
varying vec3 rock_normal;

void vertex() {
	rock_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	rock_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
#ifdef WATCH_STATION
	rain_face = rock_normal;
	rock_position = (stone_coast_from_world * vec4(rock_position, 1.0)).xyz;
	rock_normal = normalize(mat3(stone_coast_from_world) * rock_normal);
#endif
}

float grain_hash(vec2 cell) {
	vec3 p = fract(cell.xyx * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float stone_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(p));
	return mix(mix(grain_hash(cell), grain_hash(cell + vec2(1, 0)), t.x),
		mix(grain_hash(cell + vec2(0, 1)), grain_hash(cell + vec2(1)), t.x), t.y);
}

float layer_strength(vec3 p, float fold) {
	// Use the tilted bedding plane from the bake so pale ledges follow the outcrop through the arch.
	float strike = dot(p.xz, vec2(0.82, 0.57));
	float height = dot(p, vec3(0.25, 0.92, -0.29)) + 1.4 * sin(strike / 29.0);
	float lamina = stone_noise(vec2(height * 0.83 + fold * 0.64, 2.7));
	float bed = stone_noise(vec2(height * 0.17, 4.2));
	return mix(bed, lamina, 0.32);
}

float mineral_grain(vec3 p, vec3 face) {
	const float PIGMENT_TILE_METRES = 3.8;
	vec3 uv = p / PIGMENT_TILE_METRES;
	vec3 weight = abs(face) * abs(face);
	weight /= dot(weight, vec3(1.0));
	float flakes = dot(weight, vec3(texture(grain_pigment, uv.zy).r,
			texture(grain_pigment, uv.xz).r, texture(grain_pigment, uv.xy).r));
	return smoothstep(0.12, 0.31, flakes);
}

vec3 fractured_normal(vec3 n, vec3 position_view, float relief) {
	vec3 dx = dFdx(position_view);
	vec3 dy = dFdy(position_view);
	vec3 plane = cross(dx, dy);
	float area = dot(plane, n);
	vec2 rise = vec2(dFdx(relief), dFdy(relief));
	if (abs(area) < 0.000001) {
		return n;
	}
	vec3 facet = normalize(plane) * sign(area);
	vec3 grain_slope = (cross(dy, n) * rise.x + cross(n, dx) * rise.y) / area;
	return normalize(mix(n, facet, 0.32) - grain_slope / max(1.0, length(grain_slope) * 2.5));
}

vec3 dry_stone(vec3 p, vec3 face, float grain, out float relief, out float tidemark) {
	vec2 strike = vec2(p.x + p.z * 0.47, p.z - p.x * 0.31);
	float fold = stone_noise(strike * 0.061);
	float patina = stone_noise(strike * 0.23 + vec2(0.12, -0.27) * p.y);
	float exposure = stone_noise(strike * 0.08 + vec2(-0.025, 0.055) * p.y);
	float bed = mix(0.52, layer_strength(p, fold), 0.29 + 0.58 * exposure);
	float runoff = stone_noise(strike * 0.43 + vec2(fold * 1.8, p.y * 0.044));
	vec3 stone = mix(marl.rgb, weathered_limestone.rgb, smoothstep(0.07, 0.68, bed + (patina - 0.5) * 0.19));
	stone = mix(stone, pale_beds.rgb, 0.38 * smoothstep(0.48, 0.82, bed + (patina - 0.5) * 0.42));
	stone *= 0.78 + 0.29 * grain + 0.14 * patina;
#ifdef WATCH_STATION
	float bedding = dot(p, vec3(0.25, 0.92, -0.29)) + 1.4 * sin(dot(p.xz, vec2(0.82, 0.57)) / 29.0);
	float seam = abs(fract(bedding / 4.7 + 0.16 * fold) - 0.5);
	float recess = (1.0 - smoothstep(0.015, 0.09 + fwidth(bedding / 4.7), seam)) * smoothstep(0.32, 0.72, patina);
	stone = mix(stone, marl.rgb * 0.67, 0.44 * recess * (1.0 - abs(face.y)));
#endif
	stone *= 1.0 - 0.26 * (1.0 - abs(face.y)) * smoothstep(0.54, 0.88, runoff);
	float topsoil = smoothstep(0.56, 0.91, face.y) * smoothstep(4.0, 12.0, p.y);
	float turf = topsoil * smoothstep(0.23, 0.73, fold * 0.59 + patina * 0.41) * (1.0 - trail_wear);
	tidemark = 1.0 - smoothstep(0.5, 3.7, p.y + fold * 1.2);
	relief = 0.036 * grain + 0.11 * patina + 0.075 * bed;
	return mix(stone, ledge_turf.rgb * (0.78 + 0.36 * grain), turf * 0.84) * (1.0 - 0.45 * tidemark);
}

void fragment() {
	vec3 p = rock_position;
	vec3 face = normalize(rock_normal);
	float grain = mineral_grain(p, face);
	float relief, tidemark;
	ALBEDO = dry_stone(p, face, grain, relief, tidemark);
	NORMAL = fractured_normal(normalize(NORMAL), VERTEX, relief);
	ROUGHNESS = mix(0.93 - 0.09 * trail_wear, 0.58, tidemark);
#ifdef WATCH_STATION
	rain_finish(surface_moisture(rain_face), grain, 0.38, ALBEDO, ROUGHNESS);
	if (p.y < coastal_tide_level + 7.0 && coastal_wet_enabled) {
		float submerged = 1.0 - smoothstep(coastal_tide_level - 0.2, coastal_tide_level + 0.35, p.y);
		coat_with_seawater(max(submerged, seawater_film(p)), ALBEDO, ROUGHNESS);
	}
	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	if (ROUGHNESS < 0.55) {
		RADIANCE = stone_sky_occlusion(world, mat3(INV_VIEW_MATRIX) * reflect(-VIEW, NORMAL), ROUGHNESS);
	} else {
		RADIANCE = vec4(0.0);
	}
	land_sun_visibility = surface_directional_transmission(world, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = terrain_skylight(UV2, land_sky_fill(NORMAL, INV_VIEW_MATRIX, world));
#endif
}
