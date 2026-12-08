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

// The same dipping plane shaped the rock mesh. Brush marks laid in this frame follow the ledges through the arch.
float bedding_height(vec3 p) {
	float strike = dot(p.xz, vec2(0.82, 0.57));
	return dot(p, vec3(0.25, 0.92, -0.29)) + 1.4 * sin(strike / 29.0);
}

float layer_strength(float height, float fold) {
	float lamina = stone_noise(vec2(height * 0.83 + fold * 0.64, 2.7));
	float bed = stone_noise(vec2(height * 0.17, 4.2));
	return mix(bed, lamina, 0.32);
}

vec4 rock_pigment(sampler2D tile, vec3 uv, vec3 weights) {
	return texture(tile, uv.zy) * weights.x + texture(tile, uv.xz) * weights.y
			+ texture(tile, uv.xy) * weights.z;
}

// Broad pigment follows broken slabs. The three-dimensional offsets carry strokes across adjoining faces.
vec2 slab_pigment(vec3 p, float bedding) {
	vec2 strike = vec2(0.82 * p.x + 0.57 * p.z, -0.57 * p.x + 0.82 * p.z);
	float fracture = stone_noise(strike * 0.047 + p.y * vec2(0.017, -0.032));
	vec2 stroke = vec2(strike.x * 0.12 + strike.y * 0.037, bedding * 0.22 - strike.y * 0.055);
	float plane = stone_noise(stroke + vec2(1.9, -2.3) * fracture);
	return vec2(fracture, smoothstep(0.33, 0.74, plane));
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
	return normalize(mix(n, facet, 0.23) - grain_slope / max(1.0, length(grain_slope) * 2.5));
}

vec3 dry_stone(vec3 p, vec3 face, float bedding, vec2 brush, float grain, out float relief, out float tidemark) {
	vec2 strike = vec2(p.x + p.z * 0.47, p.z - p.x * 0.31);
	float fold = stone_noise(strike * 0.061);
	float patina = stone_noise(strike * 0.23 + vec2(0.12, -0.27) * p.y);
	float exposure = stone_noise(strike * 0.08 + vec2(-0.025, 0.055) * p.y);
	float bed = layer_strength(bedding, fold);
	float runoff = stone_noise(strike * 0.43 + vec2(fold * 1.8, p.y * 0.044));
	float visible_bed = smoothstep(0.40, 0.76, exposure) * smoothstep(0.36, 0.76, brush.x);
	float deposit = 0.37 + 0.19 * brush.x + 0.23 * (brush.y - 0.5) + 0.12 * (patina - 0.5);
	deposit += 0.42 * visible_bed * (bed - 0.42);
	vec3 stone = mix(marl.rgb, weathered_limestone.rgb, smoothstep(0.28, 0.58, deposit));
	stone = mix(stone, pale_beds.rgb, 0.52 * smoothstep(0.48, 0.68, deposit));
	stone *= 0.83 + 0.10 * grain + 0.25 * brush.y;
#ifdef WATCH_STATION
	float seam_phase = bedding / 4.7 + 0.16 * fold;
	float seam = abs(fract(seam_phase) - 0.5);
	float width = fwidth(seam_phase);
	float resolved = 1.0 - smoothstep(0.20, 0.50, width);
	float recess = (1.0 - smoothstep(0.015, 0.09 + width, seam)) * resolved * smoothstep(0.32, 0.72, patina);
	stone = mix(stone, marl.rgb * 0.67, 0.23 * recess * (1.0 - abs(face.y)));
#endif
	stone *= 1.0 - 0.26 * (1.0 - abs(face.y)) * smoothstep(0.54, 0.88, runoff);
	float topsoil = smoothstep(0.56, 0.91, face.y) * smoothstep(4.0, 12.0, p.y);
	float turf = topsoil * smoothstep(0.23, 0.73, fold * 0.59 + patina * 0.41) * (1.0 - trail_wear);
	tidemark = 1.0 - smoothstep(0.5, 3.7, p.y + fold * 1.2);
	// Differentiate metre-scale relief only. A filtered colour texture still has a discrete per-quad slope.
	relief = 0.14 * brush.x + 0.08 * patina + 0.066 * bed;
	return mix(stone, ledge_turf.rgb * (0.83 + 0.17 * grain + 0.19 * brush.y), turf * 0.84) * (1.0 - 0.45 * tidemark);
}

#ifdef WATCH_STATION
vec3 limestone_daylight_glaze(vec3 world_normal, float sun_visibility, float pigment) {
	float sky_peak = max(max(sky_diffuse_l0.r, sky_diffuse_l0.b), 0.0001);
	float blue = (sky_diffuse_l0.b - sky_diffuse_l0.r) / sky_peak;
	float daylight = smoothstep(0.03, 0.32, solar_direction.y) * smoothstep(0.0, 0.24, sky_diffuse_strength);
	float sky_colour = smoothstep(-0.30, 0.15, blue);
	float direct = max(dot(world_normal, solar_direction), 0.0) * sun_visibility;
	// Mineral loads interrupt the edge of a turning plane. Both fully lit and fully shaded faces remain coherent.
	float edge = (pigment - 0.5) * 0.13;
	float exposed = smoothstep(0.01 + edge, 0.64 + edge, direct);
	vec3 slate = mix(vec3(1.0), vec3(0.13, 1.48, 2.15), sky_colour);
	float shade = (1.0 - exposed) * (1.0 - 0.42 * exposed);
	return mix(vec3(1.0), mix(vec3(1.05, 1.01, 0.93), slate, shade), daylight);
}
#endif

void fragment() {
	vec3 p = rock_position;
	vec3 face = normalize(rock_normal);
	const float MINERAL_TILE_M = 3.8;
	vec3 weights = face * face;
	float bedding = bedding_height(p);
	vec2 brush = slab_pigment(p, bedding);
	vec3 bed_frame = vec3(p.x, bedding, p.z) + 1.7 * sin(p.zxy * 0.073 + p.yzx * 0.045);
	float dry_brush = rock_pigment(grain_pigment, bed_frame / 18.0, weights).r;
	brush.y = 0.62 * brush.y + 0.38 * smoothstep(0.11, 0.30, dry_brush);
	float grain = smoothstep(0.12, 0.31, rock_pigment(grain_pigment, p / MINERAL_TILE_M, weights).r);
	float relief, tidemark;
	ALBEDO = dry_stone(p, face, bedding, brush, grain, relief, tidemark);
	NORMAL = fractured_normal(normalize(NORMAL), VERTEX, relief);
	ROUGHNESS = mix(0.93 - 0.09 * trail_wear, 0.58, tidemark);
#ifdef WATCH_STATION
	rain_finish(surface_moisture(rain_face), grain, 0.38, ALBEDO, ROUGHNESS);
	if (coastal_wet_enabled) {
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
	float carrier = solar_cloud_reference_gain(solar_direction);
	if (cloud_wall_front.w > 0.0) { carrier *= cloud_wall_light_carriers.x; }
	float beam = clamp(land_sun_visibility * carrier, 0.0, 1.0);
	ALBEDO *= limestone_daylight_glaze(normalize(mat3(INV_VIEW_MATRIX) * NORMAL), beam, brush.y);
	land_specular = SPECULAR;
	painted_form_strength = mix(0.35, 0.76, smoothstep(0.18, 0.78, ROUGHNESS));
	IRRADIANCE = terrain_skylight(UV2, land_sky_fill(NORMAL, INV_VIEW_MATRIX, world));
#endif
}
