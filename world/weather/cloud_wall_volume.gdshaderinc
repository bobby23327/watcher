// Coordinates follow the travelling front. Z runs along the shelf and Y is altitude in kilometres.
const float WALL_SCUD_CLEARANCE_KM = 0.030;
const float WALL_SKIN_KM = 0.025;
const float WALL_RAIN_TOP_KM = 0.63;
const vec3 WALL_SHELF_BILLOW_UV_PER_KM = vec3(0.72, 0.92, 0.62);
const mat3 WALL_SHELF_BILLOW_AXES = mat3(vec3(0.94, 0.10, 0.32),
		vec3(-0.09, 0.99, 0.05), vec3(-0.33, -0.07, 0.94));
const vec2 WALL_SHELF_HEIGHT_RELIEF_KM = vec2(0.12, 0.025);
const float WALL_SHELF_FLOOR_RELIEF_KM = 0.16;
const float WALL_TOWER_BASE_KM = 2.55;
const float WALL_TOWER_RECESS_KM = 1.25;
const float WALL_TOWER_RECESS_HEIGHT_KM = 3.0;
const float WALL_TOWER_TEXTURE_STRETCH_PER_KM = 0.32;
const vec2 WALL_TOWER_BREAKUP_HEIGHT_KM = vec2(0.36, 2.25);
const mat3 WALL_TOWER_BILLOW_AXES = mat3(vec3(0.89, -0.34, 0.30),
		vec3(0.18, 0.88, 0.46), vec3(-0.40, -0.34, 0.84));
const vec2 WALL_TOWER_HEIGHT_RELIEF_KM = vec2(0.32, 0.08);
const vec2 WALL_BILLOW_DEPTH_KM = vec2(0.56, 2.10);
const vec2 WALL_BILLOW_GROWTH_HEIGHT_KM = vec2(0.25, 3.10);
const float WALL_CORE_RECESS_RATIO = 0.62;
const float WALL_BILLOW_LEADING_RATIO = 0.15;
const float WALL_BILLOW_BASE_CONDENSATION = 0.67;
const float WALL_COARSE_BILLOW_CONDENSATION = 0.47;
const float WALL_BILLOW_BROAD_GAIN = 1.38;
const float WALL_BILLOW_SMALL_GAIN = 1.24;
const float WALL_BILLOW_EDGE_EROSION = 0.18;
const float WALL_COARSE_BILLOW_EROSION = 0.32;
const float WALL_BILLOW_MAX_DEPTH_RATIO = 1.26;
const vec2 WALL_TOWER_COARSE_HEIGHT_KM = vec2(5.0, 12.0);
const float WALL_CROWN_FLOOR_KM = 4.75;
const vec2 WALL_LEADING_CROWN_TOPS_KM = vec2(9.6, 20.0);
const vec2 WALL_TRAILING_CROWN_TOPS_KM = vec2(9.1, 19.1);
const vec2 WALL_LEADING_CROWN_DEPTH_KM = vec2(3.8, 10.6);
const vec4 WALL_TRAILING_CROWN_DEPTH_KM = vec4(2.6, 8.2, 12.0, 21.0);
const vec2 WALL_ICE_DEPTH_KM = vec2(5.6, 32.0);
const float WALL_ICE_MIN_CENTRE_KM = 13.3;
const vec2 WALL_ICE_RADIUS_KM = vec2(1.15, 0.48);
const float WALL_ICE_TRAILING_TOP_KM = 21.0;
const float WALL_ICE_VERTICAL_RELIEF_KM = 0.42;
const float WALL_ICE_DENSITY_RATIO = 0.085;
const float WALL_LOW_SKIN_CEILING_KM = 2.0;
const float WALL_LOW_SKIN_PER_KM = 0.047;
const float WALL_CROWN_SKIN_KM = 0.31;
const float WALL_MAX_SKIN_KM = WALL_SKIN_KM + WALL_LOW_SKIN_CEILING_KM * WALL_LOW_SKIN_PER_KM + WALL_CROWN_SKIN_KM;
const float WALL_CLOUD_TOP_KM = WALL_ICE_TRAILING_TOP_KM + WALL_ICE_RADIUS_KM.x
		+ 0.5 * WALL_ICE_VERTICAL_RELIEF_KM + WALL_MAX_SKIN_KM;
const vec2 WALL_SUN_PROBE_KM = vec2(0.115, 0.48);
const vec2 WALL_SUN_OPTICAL_WEIGHT = vec2(2.2, 4.0);
const float WALL_LIGHT_FRONT_OPACITY = 0.60;
const float WALL_SKY_OPENING_REACH_KM = 2.0;
const float WALL_DISTANT_FADE_START_KM = 65.0;
const float WALL_CLOUD_FOG_DEPTH_SCALE = 0.25;
const float WALL_PAINTED_HAZE_PER_KM = 0.031;
const float WALL_SCUD_START_KM = 0.14;
const float WALL_SCUD_TOP_KM = 0.30;
const vec2 WALL_PENDANT_DEPTH_KM = vec2(0.22, 0.92);
const float WALL_PENDANT_CANOPY_KM = 0.103;
const vec2 WALL_PENDANT_DROP_KM = vec2(0.023, 0.119);
const float WALL_PENDANT_CLEARANCE_KM = 0.028;
const vec2 WALL_PENDANT_CONTACT_RANGE = vec2(0.90, 0.969);
const vec2 WALL_DETAIL_RANGE_KM = vec2(12.0, 24.0);
const vec2 WALL_MIP_RANGE_KM = vec2(3.5, 26.0);
const float WALL_DISTANCE_MIP = 1.05;
const float WALL_COARSE_MIP_BIAS = 0.50;
const vec2 WALL_LIGHT_NORMAL_RADIUS_KM = vec2(0.06, 0.19);
const float WALL_LIGHT_NORMAL_MIP_BIAS = 0.35;
const float WALL_OPAQUE = 0.995;
const float WALL_VISIBLE_WEIGHT = 0.00001;
const int WALL_CLOUD_STEPS = 36;
const int WALL_FAR_STEPS = 8;

vec3 wall_coordinates(vec3 world) {
	vec2 tangent = vec2(-cloud_wall_front.y, cloud_wall_front.x);
	return vec3(cloud_wall_depth(world.xz), world.y, dot(world.xz + cloud_wall_motion.xy, tangent));
}

vec2 wall_halfspace(vec2 span, float at_eye, float along_ray) {
	if (along_ray == 0.0) { return at_eye < 0.0 ? vec2(1.0, 0.0) : span; }
	float crossing = -at_eye / along_ray;
	if (along_ray > 0.0) { span.x = max(span.x, crossing); }
	else { span.y = min(span.y, crossing); }
	return span;
}

vec2 wall_bounds(vec3 eye, vec3 ray, float limit_km, float near_depth, float base) {
	float flat_depth = cloud_wall_front.z - dot(eye.xz, cloud_wall_front.xy);
	vec2 span = wall_halfspace(vec2(0.0, limit_km), flat_depth + CLOUD_WALL_BEND_KM - near_depth,
			-dot(ray.xz, cloud_wall_front.xy));
	return wall_halfspace(span, eye.y - base, ray.y);
}

vec2 wall_cloud_bounds(vec3 eye, vec3 ray, float limit_km) {
	vec2 span = wall_bounds(eye, ray, min(limit_km, STORM_RAIN_RANGE_KM),
			-CLOUD_WALL_TOWER_RELIEF_KM - WALL_MAX_SKIN_KM, maritime_sea_level_km);
	return wall_halfspace(span, WALL_CLOUD_TOP_KM - eye.y, -ray.y);
}

vec2 wall_folds(float along, float cycle) {
	float phase = TAU * (cloud_wall_motion.w - cycle * 3.0);
	float bow = sin(along * 0.27 + 0.83 * sin(along * 0.11 - phase) + phase);
	float split = sin(along * 0.74 + 0.66 * bow - 2.0 * phase);
	return vec2(bow, split);
}

vec2 wall_shelf_billows(vec3 q, vec2 broad, float cycle, float lod) {
	const vec3 warp_uv = vec3(0.46, 0.33, 0.51);
	const vec3 tile_drift = vec3(-9.0, -21.0, 3.0);
	const float erosion_lod_bias = 0.15;
	vec3 uv = WALL_SHELF_BILLOW_AXES * (q * WALL_SHELF_BILLOW_UV_PER_KM);
	uv += warp_uv * vec3(broad.y, broad.x - broad.y, broad.x) + cycle * tile_drift;
	return textureLod(billows, uv + cloud_wall_motion.w, lod + erosion_lod_bias).rg - 0.5;
}

float wall_bank_front(vec2 section, float tower_relief_km) {
	const float lower_slope = 0.145;
	float rise = max(section.y - WALL_TOWER_BASE_KM, 0.0);
	float taper = WALL_TOWER_RECESS_HEIGHT_KM / (WALL_TOWER_RECESS_HEIGHT_KM + rise);
	float setback = 0.21 + lower_slope * min(section.y, WALL_TOWER_BASE_KM) + WALL_TOWER_RECESS_KM * (1.0 - taper);
	float upper_slope = WALL_TOWER_RECESS_KM / WALL_TOWER_RECESS_HEIGHT_KM * taper * taper;
	float slope = mix(lower_slope, upper_slope, step(0.001, rise));
	float aloft = smoothstep(1.9, 6.0, section.y);
	return (setback - aloft * tower_relief_km - section.x) * inversesqrt(1.0 + slope * slope);
}

float wall_pendant_floor(vec2 position, vec2 folds, vec2 skin, float cycle) {
	const vec2 lobe_frequency = vec2(9.1, 6.7);
	const vec2 roll_cycles = vec2(61.0, -89.0);
	const float swell_cycles = 149.0;
	float phase = TAU * cycle;
	float swell = 0.5 + 0.5 * sin(dot(position, vec2(4.2, 2.7)) + 2.1 * folds.y + swell_cycles * phase);
	vec2 warp = folds * vec2(2.10, 1.30) + skin.yx * vec2(1.20, 1.45);
	warp += (swell - 0.5) * vec2(0.95, -0.52);
	vec2 rim = 0.5 + 0.5 * cos(position * lobe_frequency + warp + phase * roll_cycles);
	float core = rim.x * rim.y;
	float bowl = sqrt(max(0.0, core)) * mix(core, 1.0, swell);
	float canopy_km = WALL_PENDANT_CANOPY_KM + dot(vec2(folds.x, skin.y), vec2(0.024, 0.016));
	float clearance_km = max(WALL_PENDANT_CLEARANCE_KM, canopy_km - mix(WALL_PENDANT_DROP_KM.x, WALL_PENDANT_DROP_KM.y, swell) * bowl);
	// Only a fully swollen lobe near its centre can reach the tide surface.
	float contact = smoothstep(WALL_PENDANT_CONTACT_RANGE.x, WALL_PENDANT_CONTACT_RANGE.y, core * swell);
	return mix(clearance_km, 0.0, contact);
}

float wall_billows_height(float height_km) {
	float rise = max(height_km - WALL_TOWER_BASE_KM, 0.0);
	return height_km - rise + 2.0 * rise / (1.0 + sqrt(1.0 + rise * WALL_TOWER_TEXTURE_STRETCH_PER_KM));
}

float wall_scud_tongues(vec3 q, vec2 folds, vec2 broad, vec2 skin, float cycle) {
	// Narrow gust lanes feed a rising head into the shelf. The low end is suspended over the
	// spray, with clear air above and below it between condensation patches.
	float lane = sin(5.6 * q.z - 0.85 * q.x + folds.y + 1.7 * broad.x - TAU * 6.0 * cycle);
	float roll = sin(4.2 * q.x + 1.1 * q.z + 1.5 * skin.x + folds.x + TAU * 7.0 * cycle);
	float moisture = dot(skin, vec2(0.58, 0.17)) + 0.25 * lane + 0.10 * folds.y + 0.08 * roll;
	float head = 0.5 + 0.5 * roll;
	float height = 0.063 + 0.106 * head + 0.010 * folds.y + 0.014 * skin.y;
	float thickness = 0.014 + 0.020 * head + 0.016 * smoothstep(0.12, 0.38, moisture);
	float sheet = max(abs(q.y - height) - thickness, (0.13 - moisture) * 0.48);
	return max(sheet, WALL_SCUD_START_KM - q.x);
}

struct WallShapeNoise {
	vec2 folds;
	vec2 broad;
	vec2 skin;
	vec2 tower;
	float skin_strength;
};

vec2 wall_tower_billows(vec3 position, vec2 broad, float cycle, float lod) {
	const vec3 warp_uv = vec3(0.28, 0.42, 0.29);
	const vec3 tile_drift = vec3(-5.0, -9.0, 4.0);
	const vec3 tile_offset = vec3(0.19, 0.63, 0.41);
	const float erosion_lod_bias = 0.30;
	// The broad billows steer the finer folds locally so the cloud face has no single grain direction.
	vec3 uv = WALL_TOWER_BILLOW_AXES * (position * CUMULUS_BILLOW_UV_PER_KM);
	uv += warp_uv * vec3(broad.y, broad.x, broad.x - broad.y) + cycle * tile_drift + tile_offset;
	return textureLod(billows, uv + cloud_wall_motion.w, lod + erosion_lod_bias).rg - 0.5;
}

WallShapeNoise wall_shape_noise(vec3 q, float cycle, float lod, float detail) {
	vec2 folds = wall_folds(q.z, cycle);
	vec3 position = vec3(q.x, wall_billows_height(q.y), q.z);
	vec3 uv = position * vec3(0.11, 0.15, 0.042) + cycle * vec3(-2.0, -3.0, 1.0);
	vec2 broad = textureLod(billows, uv + cloud_wall_motion.w, lod).rg - 0.5;
	float skin_strength = 1.0 - smoothstep(0.36, 1.48, q.y);
	vec2 skin = vec2(0.0);
	if (skin_strength * detail > 0.0) { skin = detail * wall_shelf_billows(q, broad, cycle, lod); }
	float breakup = smoothstep(WALL_TOWER_BREAKUP_HEIGHT_KM.x, WALL_TOWER_BREAKUP_HEIGHT_KM.y, q.y);
	vec2 tower = vec2(0.0);
	if (breakup * detail > 0.0) { tower = breakup * detail * wall_tower_billows(position, broad, cycle, lod); }
	return WallShapeNoise(folds, broad, skin, tower, skin_strength);
}

vec2 wall_billow_section(vec3 q, WallShapeNoise shape) {
	float upright = min(max(q.y, 0.12), 3.6);
	float face = q.x + 0.13 * shape.folds.x + 0.31 * shape.broad.x;
	float height = q.y - upright * (0.040 * shape.folds.y + 0.07 * shape.broad.y)
			- shape.skin_strength * dot(shape.skin, WALL_SHELF_HEIGHT_RELIEF_KM)
			- dot(shape.tower, WALL_TOWER_HEIGHT_RELIEF_KM);
	return vec2(face, height);
}

float wall_floor_km(vec3 q, WallShapeNoise shape, float cycle, float detail) {
	float scud = smoothstep(0.13, 0.35, shape.skin.x + 0.16 * shape.folds.y + 0.12 * shape.skin.y);
	float floor_km = 0.188 + 0.022 * shape.folds.x - 0.085 * scud
			- WALL_SHELF_FLOOR_RELIEF_KM * shape.skin_strength * shape.skin.x;
	if (detail > 0.0 && q.y - maritime_sea_level_km < WALL_SCUD_TOP_KM && q.x > WALL_PENDANT_DEPTH_KM.x) {
		float interior = smoothstep(WALL_PENDANT_DEPTH_KM.x, WALL_PENDANT_DEPTH_KM.y, q.x);
		float pouch_km = wall_pendant_floor(q.xz, shape.folds, shape.skin, cycle);
		floor_km = mix(floor_km, maritime_sea_level_km + pouch_km, interior * detail);
	}
	return floor_km;
}

float wall_condensed_billows(float front, float radius_km, WallShapeNoise shape, float detail) {
	vec2 lobes = shape.skin_strength * shape.skin + shape.tower;
	float near_condensation = WALL_BILLOW_BASE_CONDENSATION + WALL_BILLOW_BROAD_GAIN * cumulus_billow_relief(shape.broad)
			+ WALL_BILLOW_SMALL_GAIN * cumulus_billow_relief(lobes);
	float condensation = mix(WALL_COARSE_BILLOW_CONDENSATION + shape.broad.x, near_condensation, detail);
	float erosion_gain = mix(WALL_COARSE_BILLOW_EROSION, WALL_BILLOW_EDGE_EROSION, detail);
	float erosion = erosion_gain * max(0.0, 0.5 - lobes.y) * (1.0 - smoothstep(0.34, 0.96, condensation));
	float radius_squared = condensation - erosion;
	// Small folds can break the rim while the broad condensation keeps the billows connected.
	float depth = abs(front / radius_km - WALL_BILLOW_LEADING_RATIO);
	float envelope = (depth * depth - radius_squared) / max(0.82, 2.0 * depth);
	return radius_km * max(envelope, depth - WALL_BILLOW_MAX_DEPTH_RATIO);
}

struct WallUpperProfile {
	float setback_km;
	float crown_km;
	float ice_field;
};

float wall_ice_field(float height_km, float trailing_depth_km, float rear_crown_km, vec2 broad) {
	float spread = smoothstep(WALL_ICE_DEPTH_KM.x, WALL_ICE_DEPTH_KM.y, trailing_depth_km);
	float centre = mix(max(WALL_ICE_MIN_CENTRE_KM, rear_crown_km + 0.6), WALL_ICE_TRAILING_TOP_KM, spread);
	float half_thickness = mix(WALL_ICE_RADIUS_KM.x, WALL_ICE_RADIUS_KM.y, spread);
	float erosion = 0.63 * max(0.0, 0.17 + 0.32 * spread - dot(broad, vec2(0.82, 0.47)));
	float sheet = abs(height_km - centre - WALL_ICE_VERTICAL_RELIEF_KM * broad.y) - half_thickness + erosion;
	float reach = max(WALL_ICE_DEPTH_KM.x - trailing_depth_km, trailing_depth_km - WALL_ICE_DEPTH_KM.y);
	return max(sheet, reach);
}

WallUpperProfile wall_upper_profile(vec3 q, vec2 broad) {
	if (q.y <= WALL_TOWER_BASE_KM) {
		return WallUpperProfile(0.0, WALL_CROWN_FLOOR_KM, WALL_ICE_MIN_CENTRE_KM - q.y);
	}
	// Offsetting the rear crests along the same chart leaves gaps through both ranks of towers.
	float phase = TAU * cloud_wall_motion.w;
	float swell = sin(0.124 * q.z + phase);
	float leading = sin(0.397 * q.z + 0.90 * swell - 0.60 * phase);
	float trailing = sin(0.267 * q.z - 0.80 * swell + phase + 1.22);
	float lead = smoothstep(-0.74, 0.84, leading + 0.29 * swell);
	float rear = smoothstep(-0.79, 0.85, trailing - 0.32 * leading);
	float setback = mix(2.05, -0.35, lead) + 0.24 * swell;
	float depth = q.x - (1.6 * trailing - 0.72 * swell);
	float lead_crown_km = mix(WALL_LEADING_CROWN_TOPS_KM.x, WALL_LEADING_CROWN_TOPS_KM.y, lead);
	float rear_crown_km = mix(WALL_TRAILING_CROWN_TOPS_KM.x, WALL_TRAILING_CROWN_TOPS_KM.y, rear);
	float fore = 1.0 - smoothstep(WALL_LEADING_CROWN_DEPTH_KM.x, WALL_LEADING_CROWN_DEPTH_KM.y, q.x - setback);
	float aft = smoothstep(WALL_TRAILING_CROWN_DEPTH_KM.x, WALL_TRAILING_CROWN_DEPTH_KM.y, depth)
			* (1.0 - smoothstep(WALL_TRAILING_CROWN_DEPTH_KM.z, WALL_TRAILING_CROWN_DEPTH_KM.w, depth));
	float top = max(mix(WALL_CROWN_FLOOR_KM, lead_crown_km, fore), mix(WALL_CROWN_FLOOR_KM, rear_crown_km, aft));
	return WallUpperProfile(setback, top, wall_ice_field(q.y, depth, rear_crown_km, broad));
}

float wall_body_field(vec3 q, WallShapeNoise shape, float cycle, WallUpperProfile upper, float detail) {
	vec2 section = wall_billow_section(q, shape);
	float tower_lean_km = 0.33 * shape.folds.x + 1.10 * shape.broad.x;
	section.x -= upper.setback_km * smoothstep(WALL_TOWER_BASE_KM, 6.0, q.y);
	float front = wall_bank_front(section, tower_lean_km);
	float growth = smoothstep(WALL_BILLOW_GROWTH_HEIGHT_KM.x, WALL_BILLOW_GROWTH_HEIGHT_KM.y, q.y);
	float radius_km = mix(WALL_BILLOW_DEPTH_KM.x, WALL_BILLOW_DEPTH_KM.y, growth);
	float solid = front + WALL_CORE_RECESS_RATIO * radius_km;
	float billows_field = wall_condensed_billows(front, radius_km, shape, detail);
	float body = joined_clouds(solid, billows_field, 0.18 * radius_km);
	body = max(body, wall_floor_km(q, shape, cycle, detail) - q.y);
	body = max(body, section.y - upper.crown_km);
	if (q.y < WALL_SCUD_TOP_KM && q.x > WALL_SCUD_START_KM - 0.08) {
		float scud = wall_scud_tongues(q, shape.folds, shape.broad, shape.skin, cycle);
		float clearance = maritime_sea_level_km + WALL_SCUD_CLEARANCE_KM - q.y;
		body = joined_clouds(body, max(scud, clearance), 0.025);
	}
	return max(max(maritime_sea_level_km - q.y, -CLOUD_WALL_TOWER_RELIEF_KM - q.x), body);
}

struct WallMedium {
	vec2 bank;
	float ice_field;
};

WallMedium wall_medium(vec3 world, float lod, float detail) {
	vec3 q = wall_coordinates(world);
	float cycle = cloud_wall_motion.z / CLOUD_WALL_LOOP_SECONDS;
	WallShapeNoise shape = wall_shape_noise(q, cycle, lod, detail);
	WallUpperProfile upper = wall_upper_profile(q, shape.broad);
	float moisture = dot(shape.broad, vec2(0.70, 0.22)) + shape.skin_strength * dot(shape.skin, vec2(0.90, 0.31))
			+ 0.065 * shape.folds.y + dot(shape.tower, vec2(0.33, 0.16));
	vec2 bank = vec2(wall_body_field(q, shape, cycle, upper, detail), mix(0.27, 1.90, smoothstep(-0.15, 0.15, moisture)));
	return WallMedium(bank, upper.ice_field);
}

float wall_medium_field(WallMedium medium) {
	return min(medium.bank.x, medium.ice_field);
}

float wall_field(vec3 world, float lod, float detail) {
	return wall_medium_field(wall_medium(world, lod, detail));
}

float wall_bank_density(vec2 medium, float skin_km) {
	float occupied = 1.0 - smoothstep(-skin_km, skin_km, medium.x);
	float core = smoothstep(skin_km, 3.0 * skin_km, -medium.x);
	return occupied * mix(medium.y, 1.0, core);
}

float wall_density(WallMedium medium, float skin_km) {
	float bank = wall_bank_density(medium.bank, skin_km);
	float ice = 1.0 - smoothstep(-skin_km, skin_km, medium.ice_field);
	return max(bank, WALL_ICE_DENSITY_RATIO * ice);
}

float wall_view_detail(float distance_km) {
	return 1.0 - smoothstep(WALL_DETAIL_RANGE_KM.x, WALL_DETAIL_RANGE_KM.y, distance_km);
}

float wall_view_mip(float distance_km, float detail) {
	return WALL_DISTANCE_MIP * smoothstep(WALL_MIP_RANGE_KM.x, WALL_MIP_RANGE_KM.y, distance_km)
			+ (1.0 - detail) * WALL_COARSE_MIP_BIAS;
}

float wall_step_footprint(float t, vec2 span, float height_km, float crown) {
	float footprint = max(0.026 + 0.005 * min(t, 12.0), 0.16 * (t - span.x));
	float fine = 0.19 + 0.022 * min(t, 32.0);
	float coarse = max(fine, (span.y - span.x) / float(WALL_CLOUD_STEPS - 6));
	float upper = smoothstep(WALL_TOWER_COARSE_HEIGHT_KM.x, WALL_TOWER_COARSE_HEIGHT_KM.y, height_km);
	return mix(footprint, mix(min(footprint, fine), coarse, upper), crown);
}

float wall_skin_km(float height_km, float crown) {
	return WALL_SKIN_KM + clamp(height_km, 0.0, WALL_LOW_SKIN_CEILING_KM) * WALL_LOW_SKIN_PER_KM + WALL_CROWN_SKIN_KM * crown;
}

float wall_step_opacity(WallMedium medium, float skin_km, float crown, float step_km) {
	float extinction = 24.0 / (1.0 + 8.0 * crown);
	return 1.0 - exp(-wall_density(medium, skin_km) * extinction * step_km);
}

float wall_view_sample_km(vec2 span, float start_km, float end_km, bool coarse) {
#ifdef CLOUD_COMPUTE
	if (coarse) { return mix(start_km, end_km, cloud_jitter); }
	if (start_km == span.x) {
		// The adaptive march still integrates from the entry of the wall.
		float first_end = min(span.y, start_km + wall_step_footprint(start_km, span, 0.0, 0.0));
		return mix(start_km, first_end, cloud_jitter);
	}
#endif
	return coarse ? 0.5 * (start_km + end_km) : start_km;
}

vec3 wall_view_step(vec3 eye, vec3 ray, vec2 span, float start_km, float end_km, bool coarse) {
	float at_km = wall_view_sample_km(span, start_km, end_km, coarse);
	vec3 p = eye + ray * at_km;
	float detail = wall_view_detail(at_km);
	WallMedium medium = wall_medium(p, wall_view_mip(at_km, detail), detail);
	float crown = smoothstep(1.85, 8.2, p.y);
	float skin = wall_skin_km(p.y, crown);
	if (!coarse) {
		float footprint = wall_step_footprint(start_km, span, p.y, crown);
		float empty_km = 0.73 * (wall_medium_field(medium) - skin);
		end_km = min(span.y, max(start_km + max(footprint, empty_km), end_km));
		if (at_km == start_km) { at_km += min(0.5 * (end_km - start_km), skin); }
	}
	return vec3(end_km, at_km, wall_step_opacity(medium, skin, crown, end_km - start_km));
}

struct WallViewHit {
	vec2 body;
	vec2 fringe;
	float shading_km;
};

struct WallViewIntegral {
	vec2 fringe;
	float first_km;
	float shading_moment;
	float moment;
	float opacity;
};

void wall_accumulate_view(inout WallViewIntegral view, vec2 optical, bool track_fringe) {
	float at_km = optical.x;
	float weight = (1.0 - view.opacity) * optical.y;
	view.moment += weight * at_km;
	// Inner folds should not pull the visible face's lighting point behind the near bank.
	view.shading_moment += min(weight, max(0.0, WALL_LIGHT_FRONT_OPACITY - view.opacity)) * at_km;
#ifdef WALL_RAY_REPLAY
	bool track_first = true;
#else
	bool track_first = track_fringe;
#endif
	if (track_first && weight > WALL_VISIBLE_WEIGHT) {
		if (view.first_km < 0.0) { view.first_km = at_km; }
		if (track_fringe) {
			float near_weight = weight * (1.0 - smoothstep(0.045, 0.18, at_km - view.first_km));
			view.fringe += vec2(at_km, 1.0) * near_weight;
		}
	}
	view.opacity += weight;
}

float wall_step_end(vec2 span, int index, int budget, bool coarse) {
	if (index == budget) { return span.y; }
	float progress = float(index) / float(budget);
	// Concentrate samples around the front edge while guaranteeing coverage of the grazing path.
	return mix(span.x, span.y, progress * progress * (coarse ? 1.0 : progress));
}

WallViewIntegral wall_trace_view(vec3 eye, vec3 ray, vec2 span, out float end_km) {
	WallViewIntegral view = WallViewIntegral(vec2(0.0), -1.0, 0.0, 0.0, 0.0);
	end_km = span.x;
	if (span.y <= span.x) { return view; }
	vec2 near_span = vec2(span.x, min(span.y, WALL_DETAIL_RANGE_KM.y));
	vec2 far_span = vec2(max(span.x, near_span.y), span.y);
	int near_budget = WALL_CLOUD_STEPS - (near_span.y < span.y ? WALL_FAR_STEPS : 0);
	int far_steps = 0;
	bool track_fringe = discharge_active();
	for (int i = 0; i < WALL_CLOUD_STEPS; i++) {
		if (end_km >= span.y || view.opacity >= WALL_OPAQUE) { break; }
		bool coarse = end_km >= near_span.y;
		if (coarse) { far_steps++; }
		vec2 band = coarse ? far_span : near_span;
		float step_end_km = wall_step_end(band, coarse ? far_steps : i + 1, coarse ? WALL_FAR_STEPS : near_budget, coarse);
		vec3 step_sample = wall_view_step(eye, ray, band, end_km, step_end_km, coarse);
		wall_accumulate_view(view, step_sample.yz, track_fringe);
		end_km = step_sample.x;
	}
	return view;
}

WallViewHit wall_cloud_hit(vec3 eye, vec3 ray, vec2 span) {
	float end_km;
	WallViewIntegral view = wall_trace_view(eye, ray, span, end_km);
	float shading_km = view.shading_moment / max(min(view.opacity, WALL_LIGHT_FRONT_OPACITY), WALL_VISIBLE_WEIGHT);
	return WallViewHit(vec2(view.moment / max(view.opacity, WALL_VISIBLE_WEIGHT), view.opacity), view.fringe, shading_km);
}

#ifdef WALL_RAY_REPLAY
const int WALL_EXIT_MISS = 0;
const int WALL_EXIT_OPAQUE = 1;
const int WALL_EXIT_VOLUME = 2;
const int WALL_EXIT_SCENE = 3;
const int WALL_EXIT_SKY = 4;
const int WALL_EXIT_BUDGET = 5;

int wall_ray_exit(vec2 span, float limit_km, float end_km, float opacity) {
	if (span.y <= span.x) { return WALL_EXIT_MISS; }
	if (opacity >= WALL_OPAQUE) { return WALL_EXIT_OPAQUE; }
	if (end_km < span.y) { return WALL_EXIT_BUDGET; }
	if (span.y < min(limit_km, STORM_RAIN_RANGE_KM)) { return WALL_EXIT_VOLUME; }
	return limit_km < STORM_RAIN_RANGE_KM ? WALL_EXIT_SCENE : WALL_EXIT_SKY;
}

vec3 wall_ray_statistics(vec3 eye, vec3 ray, float limit_km) {
	vec2 span = wall_cloud_bounds(eye, ray, limit_km);
	float end_km;
	WallViewIntegral view = wall_trace_view(eye, ray, span, end_km);
	return vec3(view.first_km, 1.0 - view.opacity, float(wall_ray_exit(span, limit_km, end_km, view.opacity)));
}
#endif

vec3 wall_normal(vec3 p, float distance_km) {
	float relief = mix(WALL_LIGHT_NORMAL_RADIUS_KM.x, WALL_LIGHT_NORMAL_RADIUS_KM.y, smoothstep(0.7, 16.0, distance_km));
	vec2 d = vec2(relief, -relief);
	float detail = wall_view_detail(distance_km);
	// Shade the shoulders of the billows across the fine erosion that shapes their outlines.
	float lod = wall_view_mip(distance_km, detail) + WALL_LIGHT_NORMAL_MIP_BIAS;
	vec3 grad = d.xyy * wall_field(p + d.xyy, lod, detail) + d.yyx * wall_field(p + d.yyx, lod, detail)
			+ d.yxy * wall_field(p + d.yxy, lod, detail) + d.xxx * wall_field(p + d.xxx, lod, detail);
	return grad * inversesqrt(max(dot(grad, grad), 0.00000001));
}

float wall_luminance(vec3 light) {
	return dot(light, vec3(0.2126, 0.7152, 0.0722));
}

vec3 wall_light_tint(vec3 incident, float chroma) {
	return mix(vec3(wall_luminance(incident)), incident, chroma);
}

struct WallLightSample {
	float optical_depth;
	float grazing;
	float translucency;
	float open_sea;
};

vec3 wall_exterior_light(vec3 n, vec3 ray, CloudLighting light, WallLightSample sample_light, float aloft) {
	float sky = smoothstep(-0.75, 0.72, n.y);
	float incidence = smoothstep(-0.19, 0.90, dot(n, light.source));
	float forward = max(dot(ray, light.source), 0.0);
	float opening = exp(-0.48 * sample_light.optical_depth);
	float fill = 0.085 + 0.19 * sky + 0.14 * opening + aloft * (0.16 + 0.19 * sky);
	float seaward = 0.5 + 0.5 * dot(n.xz, cloud_wall_front.xy);
	float side_fill = sample_light.open_sea * (0.08 + 0.26 * seaward * seaward) * (1.0 - 0.45 * sky);
	float scatter = cloud_multiple_scattering(sample_light.optical_depth, light.phase);
	float silver = sample_light.translucency * (0.045 + 0.11 * forward * forward);
	float sun = scatter * (incidence * (0.07 + 0.14 * aloft) + sample_light.grazing * silver);
	vec3 diffuse = wall_light_tint(light.ambient, 0.25 + 0.17 * aloft) * fill
			+ wall_light_tint(mix(light.ambient, light.haze, 0.26), 0.50) * side_fill;
	float value = wall_luminance(diffuse);
	float cool = smoothstep(0.055, 0.25, (diffuse.b - diffuse.r) / max(value, 0.0001));
	float belly = (1.0 - aloft) * (1.0 - sky) * (1.0 - sample_light.translucency);
	float midday = smoothstep(0.065, 0.25, solar_direction.y);
	diffuse = mix(diffuse, vec3(value), 0.35 * belly * cool * midday);
	return diffuse + wall_light_tint(light.direct, 0.66 + 0.24 * aloft) * sun;
}

vec3 wall_underside_light(vec3 n, vec3 ambient) {
	vec3 from_open_water = vec3(0.8 * cloud_wall_front.x, -0.6, 0.8 * cloud_wall_front.y);
	float facing = smoothstep(-0.30, 0.86, dot(n, from_open_water));
	return wall_light_tint(ambient, 0.42) * WALL_DIFFUSE_TRANSMISSION * mix(0.18, 0.88, facing);
}

float wall_sun_depth(vec3 p, vec3 source, float aloft, float distance_km) {
	vec2 probe_km = mix(1.0, 2.4, aloft) * WALL_SUN_PROBE_KM;
	float detail = wall_view_detail(distance_km);
	float bias = WALL_COARSE_MIP_BIAS * (1.0 - detail);
	float near_density = wall_density(wall_medium(p + source * probe_km.x, 0.75 + bias, detail), 0.09);
	float far_density = wall_density(wall_medium(p + source * probe_km.y, 1.7 + bias, detail), 0.19);
	return dot(vec2(near_density, far_density), WALL_SUN_OPTICAL_WEIGHT);
}

vec3 wall_cloud_air(vec3 daylight, vec3 haze, vec3 ray, float distance_km, float aloft) {
	if (physical_atmosphere()) { return receive_aerial_perspective(daylight, ray, distance_km); }
	if (maritime_visibility_profile.w > 0.0) { return daylight; }
	float optical_fade = 1.0 - exp(-WALL_PAINTED_HAZE_PER_KM * distance_km);
	return mix(daylight, haze, optical_fade * (0.48 + 0.22 * aloft));
}

vec3 wall_cloud_radiance(vec3 p, vec3 ray, float distance_km, float opacity, CloudLighting light, out vec3 n) {
	light = wall_filtered_cloud_lighting(light, p, ray);
	vec3 q = wall_coordinates(p);
	n = wall_normal(p, distance_km);
	float aloft = smoothstep(1.45, 6.4, q.y);
	float optical_depth = wall_sun_depth(p + mix(0.035, 0.17, aloft) * n, light.source, aloft, distance_km);
	float thin = 1.0 - abs(dot(n, ray));
	float open_sea = (1.0 - smoothstep(-0.45, 1.25, q.x)) * (1.0 - aloft);
	WallLightSample sample_light = WallLightSample(optical_depth, thin, 1.0 - smoothstep(0.35, 0.995, opacity), open_sea);
	vec3 daylight = wall_exterior_light(n, ray, light, sample_light, aloft);
	float edge_light = max(1.0 - smoothstep(0.02, 1.5, q.x), aloft * (0.64 + 0.36 * exp(-0.48 * optical_depth)));
	vec3 air = wall_cloud_air(daylight, light.haze, ray, distance_km, aloft);
	return mix(wall_underside_light(n, light.ambient), air, edge_light);
}

vec3 wall_background_air(vec3 eye, vec3 ray, vec3 sky) {
	if (cloud_wall_front.w <= 0.0) { return sky; }
	vec2 open_xz = eye.xz + ray.xz * WALL_SKY_OPENING_REACH_KM;
	float local_sky = max(cloud_wall_daylight(eye.xz), cloud_wall_daylight(open_xz));
	float optical = maritime_wall_optical_depth(eye, ray, vec2(0.0, STORM_RAIN_RANGE_KM),
			maritime_sea_level_km, cloud_wall_front);
	vec3 airlight = maritime_visibility_profile.w > 0.0 ? maritime_visibility_profile.rgb
			: horizon_light(ray, squall, anomaly) * wall_sky_transmission(eye.xz);
	return mix(maritime_wall_airlight(airlight), sky * local_sky, exp(-optical));
}

float wall_rain_density(vec3 p) {
	vec3 q = wall_coordinates(p);
	float cycle = cloud_wall_motion.z / CLOUD_WALL_LOOP_SECONDS;
	vec2 fetch = vec2(q.z * 0.080, q.x * 0.135) + cloud_wall_motion.w;
	float lanes = textureLod(vapor, fetch + cycle * vec2(1.0, -2.0), 1.0).r;
	float streaks = textureLod(vapor, fetch * vec2(6.8, 1.8) + vec2(0.19, -0.12) * q.y, 1.0).r;
	float fringe = rf_wall_rain_envelope(q.x / RF_KILOMETRES_PER_METRE);
	float rain = 0.075 + 2.5 * smoothstep(0.29, 0.68, lanes + 0.25 * (streaks - 0.5));
	return fringe * rain;
}

vec2 wall_rain_hit(vec3 eye, vec3 ray, vec2 span) {
	float length_km = min(WALL_CURTAIN_REACH_KM, span.y - span.x);
	if (length_km <= 0.0) { return vec2(0.0); }
	float moment = 0.0, opacity = 0.0;
	for (int i = 0; i < 6; i++) {
		vec2 u = vec2(float(i), float(i + 1)) / 6.0;
		vec2 endpoints = span.x + length_km * u * u;
		float mid = 0.5 * (endpoints.x + endpoints.y);
		float density = wall_rain_density(eye + ray * mid);
		float weight = (1.0 - opacity) * (1.0 - exp(-density * (endpoints.y - endpoints.x)));
		moment += mid * weight;
		opacity += weight;
		if (opacity > 0.995) { break; }
	}
	return vec2(moment / max(opacity, 0.00001), opacity);
}

// Intervals concentrate a probe in the first cloud fold. All three follow the actual emitter,
// including a return pulse that has travelled to a different part of its channel.
float wall_flash_depth(vec3 p, vec3 offset) {
	float distance_km = length(offset);
	float near_end = min(0.20, 0.32 * distance_km);
	float middle_end = 0.57 * distance_km;
	vec3 stops = vec3(near_end, middle_end, distance_km);
	float start = 0.0, optical = 0.0;
	for (int i = 0; i < 3; i++) {
		float fraction = (0.5 * (start + stops[i])) / max(distance_km, 0.0001);
		WallMedium medium = wall_medium(p + offset * fraction, 0.75, 1.0);
		float density = (1.0 - smoothstep(-0.12, 0.045, medium.bank.x)) * medium.bank.y;
		optical += density * (stops[i] - start) * (1.17 + 0.85 * smoothstep(0.06, 0.50, -medium.bank.x));
		start = stops[i];
	}
	return optical * cloud_wall_front.w;
}

// Merge nearby optical moments continuously. A detached foreground bank keeps its own
// source ray, while an opaque, contiguous face needs only one light-path estimate.
void wall_flash_layers(vec2 body, vec2 fringe, vec2 rain, out vec3 depths, out vec3 weights) {
	float rear = max(0.0, body.y - fringe.y);
	float front_km = fringe.x / max(fringe.y, 0.00001);
	float rear_km = (body.x * body.y - fringe.x) / max(rear, 0.00001);
	rear *= smoothstep(0.09, 0.20, abs(rear_km - front_km));
	float front = max(0.0, body.y - rear);
	depths = vec3((body.x * body.y - rear_km * rear) / max(front, 0.00001), rear_km, rain.x);
	weights = vec3((1.0 - rain.y) * vec2(front, rear), 0.12 * rain.y);
}

vec3 wall_discharge_scatter(vec3 eye, vec3 ray, WallViewHit hit, vec2 rain, vec3 body_normal) {
	vec3 depths, weights;
	wall_flash_layers(hit.body, hit.fringe, rain, depths, weights);
	float radiance = 0.0;
	for (int layer = 0; layer < 3; layer++) {
		if (weights[layer] <= 0.001) { continue; }
		vec3 p = eye + ray * depths[layer];
		vec3 n = body_normal;
		float separation = abs(depths[layer] - hit.shading_km);
		if (layer < 2 && separation > 0.075) {
			n = mix(n, wall_normal(p, depths[layer]), smoothstep(0.075, 0.22, separation));
		}
		for (int slot = 0; slot <= storm_flash_count; slot++) {
			vec4 source = discharge_source(slot);
			vec3 offset = source.xyz - p;
			float strength = discharge_strength(slot, offset, source.w);
			if (strength > 0.0001) {
				float optical = wall_flash_depth(p, offset);
				float face = dot(n, offset) * inversesqrt(max(dot(offset, offset), 0.000001));
				float rim = 1.0 - abs(dot(n, ray));
				float escape = layer == 2 ? 1.0 : 0.26 + 1.15 * smoothstep(-0.55, 0.62, face) + 1.05 * rim * rim;
				radiance += weights[layer] * strength * escape * discharge_transmission(optical) * discharge_phase(ray, offset, optical);
			}
		}
	}
	return (2.2 * DISCHARGE_TINT) * radiance;
}

vec3 wall_discharge_scatter(vec3 eye, vec3 ray, vec2 body, vec2 fringe, vec2 rain, vec3 body_normal) {
	return wall_discharge_scatter(eye, ray, WallViewHit(body, fringe, body.x), rain, body_normal);
}

float wall_distant_visibility(float depth_km) {
	return 1.0 - smoothstep(WALL_DISTANT_FADE_START_KM, STORM_RAIN_RANGE_KM, depth_km);
}

vec2 wall_foreground_rain(vec3 eye, vec3 ray, vec2 body, float limit_km) {
	if (rain_field_enabled) { return vec2(0.0); }
	float rain_limit = body.y > 0.0 ? min(limit_km, body.x) : limit_km;
	vec2 rain_span = wall_bounds(eye, ray, rain_limit, rf_wall_rain_start() * RF_KILOMETRES_PER_METRE, 0.0);
	return wall_rain_hit(eye, ray, wall_halfspace(rain_span, WALL_RAIN_TOP_KM - eye.y, -ray.y));
}

#ifdef CLOUD_COMPUTE
vec3 wall_beacon_scatter(vec3 point, vec3 ray, vec3 normal) {
	const float SHADOW_PATH_KM = 0.24;
	vec3 to_lamp = beacon_lens.xyz * WORLD_TO_KM - point;
	float energy = beacon_irradiance(point / WORLD_TO_KM, beacon_lens, beacon_axis, false);
	if (energy <= 0.0) return vec3(0.0);
	vec3 source = normalize(to_lamp);
	float density = 5.0 * wall_flash_depth(point, source * min(SHADOW_PATH_KM, length(to_lamp)));
	float face = smoothstep(-0.30, 0.75, dot(normal, source));
	float phase = 0.45 + 0.55 * min(3.0, cloud_hg(dot(ray, source), 0.54));
	return 3.8 * energy * beacon_radiance.rgb * mix(0.12, 1.15, face) * phase * exp(-density);
}

vec3 wall_beacon_light(vec3 eye, vec3 ray, WallViewHit hit, vec2 rain, float body_weight, vec3 normal) {
	if (!trace_wall_beacon) return vec3(0.0);
	vec3 light = vec3(0.0);
	if (body_weight > 0.0 && hit.shading_km < view_lighting.z) {
		light += body_weight * wall_beacon_scatter(eye + ray * hit.shading_km, ray, normal);
	}
	if (rain.y > 0.0 && rain.x < view_lighting.z) {
		vec3 point = (eye + ray * rain.x) / WORLD_TO_KM;
		light += rain.y * beacon_radiance.rgb * beacon_irradiance(point, beacon_lens, beacon_axis, false);
	}
	return light;
}
#endif

vec4 cloud_wall_layer(vec3 eye, vec3 ray, float limit_km, out float depth_km) {
	vec2 span = wall_cloud_bounds(eye, ray, limit_km);
	WallViewHit hit = wall_cloud_hit(eye, ray, span);
	vec2 body = hit.body;
	vec2 rain = wall_foreground_rain(eye, ray, body, limit_km);
	float body_weight = (1.0 - rain.y) * body.y;
	float opacity = body_weight + rain.y;
	depth_km = min(limit_km, (rain.x * rain.y + body.x * body_weight) / max(opacity, 0.00001));
	if (opacity <= 0.00001) { return vec4(0.0); }
	CloudLighting light = cloud_lighting(ray);
	vec3 color = vec3(0.0);
	if (rain.y > 0.0) {
		vec3 p = eye + ray * rain.x;
		float edge = 1.0 - smoothstep(0.20, 2.60, cloud_wall_depth(p.xz));
		vec3 rain_light = vec3(0.95, 0.98, 1.02) * wall_luminance(light.ambient);
		color = rain.y * rain_light * mix(0.002, 0.16, edge);
	}
	vec3 body_normal = vec3(0.0, -1.0, 0.0);
	if (body_weight > 0.0) {
		color += body_weight * wall_cloud_radiance(eye + ray * hit.shading_km, ray, hit.shading_km, body.y, light, body_normal);
	}
	// Surface visibility carries too much airlight for the shadowed cloud face. Rain still uses the full haze.
	float fog_depth_scale = mix(WALL_CLOUD_FOG_DEPTH_SCALE, 1.0, rain.y / opacity);
	float transmitted;
	vec4 layer = maritime_fog_layer(vec4(color, opacity), eye, ray, depth_km, fog_depth_scale, transmitted);
	float visibility = cloud_wall_front.w * wall_distant_visibility(depth_km);
	vec3 local_light = discharge_active() ? wall_discharge_scatter(eye, ray, hit, rain, body_normal) : vec3(0.0);
#ifdef CLOUD_COMPUTE
	local_light += wall_beacon_light(eye, ray, hit, rain, body_weight, body_normal);
#endif
	emit_wall_discharge(layer.rgb, local_light * transmitted, visibility);
	return layer * visibility;
}
