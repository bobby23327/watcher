// Coordinates follow the travelling front. Z runs along the shelf and Y is altitude in kilometres.
const float WALL_MIN_BASE_KM = 0.030;
const float WALL_FRONT_RELIEF_KM = 3.15;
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
const vec3 WALL_TOWER_BILLOW_UV_PER_KM = vec3(0.165, 0.17, 0.128);
const mat3 WALL_TOWER_BILLOW_AXES = mat3(vec3(0.89, -0.34, 0.30),
		vec3(0.18, 0.88, 0.46), vec3(-0.40, -0.34, 0.84));
const vec2 WALL_TOWER_HEIGHT_RELIEF_KM = vec2(0.32, 0.08);
const vec2 WALL_BILLOW_DEPTH_KM = vec2(0.56, 2.10);
const vec2 WALL_BILLOW_GROWTH_HEIGHT_KM = vec2(0.25, 3.10);
const float WALL_CORE_RECESS_RATIO = 0.62;
const float WALL_BILLOW_LEADING_RATIO = 0.15;
const float WALL_BILLOW_BASE_CONDENSATION = 0.47;
const float WALL_BILLOW_SHAPE_GAIN = 2.85;
const float WALL_BILLOW_EDGE_EROSION = 0.32;
const float WALL_BILLOW_MAX_DEPTH_RATIO = 1.26;
const float WALL_TOWER_SOLID_DEPTH_KM = 4.0;
const float WALL_TOWER_MIN_APPROACH = 0.002;
const float WALL_TOWER_VIEW_SLOPE = 0.12;
const float WALL_TOWER_OPAQUE_PATH_KM = 2.2;
const vec2 WALL_TOWER_COARSE_HEIGHT_KM = vec2(5.0, 12.0);
const vec2 WALL_SUN_PROBE_KM = vec2(0.115, 0.48);
const vec2 WALL_SUN_OPTICAL_WEIGHT = vec2(2.2, 4.0);
const float WALL_LIGHT_FRONT_OPACITY = 0.60;
const float WALL_SKY_OPENING_REACH_KM = 2.0;
const float WALL_SCUD_START_KM = 0.14;
const float WALL_SCUD_TOP_KM = 0.30;
const vec2 WALL_PENDANT_DEPTH_KM = vec2(0.16, 0.85);
const float WALL_PENDANT_TIP_KM = 0.042;
const int WALL_CLOUD_STEPS = 36;

vec3 wall_coordinates(vec3 world) {
	vec2 tangent = vec2(-cloud_wall_front.y, cloud_wall_front.x);
	return vec3(cloud_wall_depth(world.xz), world.y, dot(world.xz + cloud_wall_motion.xy, tangent));
}

vec2 wall_halfspace(vec2 span, float at_eye, float along_ray) {
	if (abs(along_ray) < 0.000001) { return at_eye < 0.0 ? vec2(1.0, 0.0) : span; }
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

vec2 wall_cloud_bounds(vec3 eye, vec3 ray, float limit_km, bool sky_visible) {
	float approach = -dot(ray.xz, cloud_wall_front.xy);
	if (ray.y > WALL_TOWER_VIEW_SLOPE && approach > 0.0) {
		float flat_depth = cloud_wall_front.z - dot(eye.xz, cloud_wall_front.xy);
		float solid = (WALL_TOWER_SOLID_DEPTH_KM - flat_depth) / max(approach, WALL_TOWER_MIN_APPROACH);
		float base = (WALL_SCUD_TOP_KM - eye.y) / ray.y;
		float tower_limit = max(0.0, max(solid, base)) + WALL_TOWER_OPAQUE_PATH_KM;
		// Sky rays can reach the tower above the regular cloud range. Scene rays still stop at depth.
		limit_km = sky_visible ? tower_limit : min(limit_km, tower_limit);
	}
	return wall_bounds(eye, ray, limit_km, -WALL_FRONT_RELIEF_KM, WALL_MIN_BASE_KM);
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
	const float erosion_lod_bias = 0.80;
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

float wall_pendant_floor(vec3 q, vec2 folds, vec2 skin, float cycle, float floor_km) {
	float interior = smoothstep(WALL_PENDANT_DEPTH_KM.x, WALL_PENDANT_DEPTH_KM.y, q.x);
	float phase = TAU * cycle;
	vec2 warp = folds * vec2(2.1, 1.3) + skin.yx * vec2(2.7, 3.1);
	vec2 lobe = 0.5 + 0.5 * cos(q.xz * vec2(13.7, 10.9) + warp + phase * vec2(47.0, -61.0));
	float shoulder = lobe.x * lobe.y;
	float peak = shoulder * (1.0 - sqrt(max(0.0, 1.0 - shoulder)));
	float swell = 0.5 + 0.5 * sin(dot(q.xz, vec2(6.7, 3.6)) + 2.1 * folds.y + 89.0 * phase);
	float reach_km = mix(0.045, 0.153, swell);
	float tip = max(WALL_PENDANT_TIP_KM, floor_km - reach_km * peak);
	return mix(floor_km, tip, interior);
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
	const float erosion_lod_bias = 1.00;
	// The broad billows steer the finer folds locally so the cloud face has no single grain direction.
	vec3 uv = WALL_TOWER_BILLOW_AXES * (position * WALL_TOWER_BILLOW_UV_PER_KM);
	uv += warp_uv * vec3(broad.y, broad.x, broad.x - broad.y) + cycle * tile_drift + tile_offset;
	return textureLod(billows, uv + cloud_wall_motion.w, lod + erosion_lod_bias).rg - 0.5;
}

WallShapeNoise wall_shape_noise(vec3 q, float cycle, float lod) {
	vec2 folds = wall_folds(q.z, cycle);
	vec3 position = vec3(q.x, wall_billows_height(q.y), q.z);
	vec3 uv = position * vec3(0.11, 0.15, 0.042) + cycle * vec3(-2.0, -3.0, 1.0);
	vec2 broad = textureLod(billows, uv + cloud_wall_motion.w, lod).rg - 0.5;
	float skin_strength = 1.0 - smoothstep(0.36, 1.48, q.y);
	vec2 skin = vec2(0.0);
	if (skin_strength > 0.0) { skin = wall_shelf_billows(q, broad, cycle, lod); }
	float breakup = smoothstep(WALL_TOWER_BREAKUP_HEIGHT_KM.x, WALL_TOWER_BREAKUP_HEIGHT_KM.y, q.y);
	vec2 tower = vec2(0.0);
	if (breakup > 0.0) { tower = breakup * wall_tower_billows(position, broad, cycle, lod); }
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

float wall_floor_km(vec3 q, WallShapeNoise shape, float cycle) {
	float scud = smoothstep(0.13, 0.35, shape.skin.x + 0.16 * shape.folds.y + 0.12 * shape.skin.y);
	float floor_km = 0.188 + 0.022 * shape.folds.x - 0.085 * scud
			- WALL_SHELF_FLOOR_RELIEF_KM * shape.skin_strength * shape.skin.x;
	if (q.y < WALL_SCUD_TOP_KM && q.x > WALL_PENDANT_DEPTH_KM.x) {
		floor_km = wall_pendant_floor(q, shape.folds, shape.skin, cycle, floor_km);
	}
	return floor_km;
}

float wall_condensed_billows(float front, float radius_km, WallShapeNoise shape) {
	vec2 lobes = shape.skin_strength * shape.skin + shape.tower;
	float condensation = WALL_BILLOW_BASE_CONDENSATION + shape.broad.x + WALL_BILLOW_SHAPE_GAIN * lobes.x;
	float erosion = WALL_BILLOW_EDGE_EROSION * max(0.0, 0.5 - lobes.y) * (1.0 - smoothstep(0.34, 0.96, condensation));
	float radius_squared = condensation - erosion;
	// Leave clear space between discrete puffs until the ray reaches the recessed bank.
	float depth = abs(front / radius_km - WALL_BILLOW_LEADING_RATIO);
	float envelope = (depth * depth - radius_squared) / max(0.82, 2.0 * depth);
	return radius_km * max(envelope, depth - WALL_BILLOW_MAX_DEPTH_RATIO);
}

float wall_body_field(vec3 q, WallShapeNoise shape, float cycle) {
	vec2 section = wall_billow_section(q, shape);
	float tower_lean_km = 0.33 * shape.folds.x + 1.10 * shape.broad.x;
	float front = wall_bank_front(section, tower_lean_km);
	float growth = smoothstep(WALL_BILLOW_GROWTH_HEIGHT_KM.x, WALL_BILLOW_GROWTH_HEIGHT_KM.y, q.y);
	float radius_km = mix(WALL_BILLOW_DEPTH_KM.x, WALL_BILLOW_DEPTH_KM.y, growth);
	float solid = front + WALL_CORE_RECESS_RATIO * radius_km;
	float billows_field = wall_condensed_billows(front, radius_km, shape);
	float body = joined_clouds(solid, billows_field, 0.18 * radius_km);
	body = max(body, wall_floor_km(q, shape, cycle) - q.y);
	if (q.y < WALL_SCUD_TOP_KM && q.x > WALL_SCUD_START_KM - 0.08) {
		body = joined_clouds(body, wall_scud_tongues(q, shape.folds, shape.broad, shape.skin, cycle), 0.025);
	}
	return max(max(WALL_MIN_BASE_KM - q.y, -WALL_FRONT_RELIEF_KM - q.x), body);
}

vec2 wall_medium(vec3 world, float lod) {
	vec3 q = wall_coordinates(world);
	float cycle = cloud_wall_motion.z / CLOUD_WALL_LOOP_SECONDS;
	WallShapeNoise shape = wall_shape_noise(q, cycle, lod);
	float moisture = dot(shape.broad, vec2(0.70, 0.22)) + shape.skin_strength * dot(shape.skin, vec2(0.90, 0.31))
			+ 0.065 * shape.folds.y + dot(shape.tower, vec2(0.33, 0.16));
	return vec2(wall_body_field(q, shape, cycle), mix(0.27, 1.90, smoothstep(-0.15, 0.15, moisture)));
}

float wall_field(vec3 world, float lod) {
	return wall_medium(world, lod).x;
}

float wall_density(vec2 medium, float skin_km) {
	float occupied = 1.0 - smoothstep(-skin_km, skin_km, medium.x);
	float core = smoothstep(skin_km, 3.0 * skin_km, -medium.x);
	return occupied * mix(medium.y, 1.0, core);
}

float wall_step_footprint(float t, vec2 span, float height_km, float crown) {
	float footprint = max(0.026 + 0.005 * min(t, 12.0), 0.16 * (t - span.x));
	float fine = 0.19 + 0.022 * min(t, 32.0);
	float coarse = max(fine, (span.y - span.x) / float(WALL_CLOUD_STEPS - 6));
	float upper = smoothstep(WALL_TOWER_COARSE_HEIGHT_KM.x, WALL_TOWER_COARSE_HEIGHT_KM.y, height_km);
	return mix(footprint, mix(min(footprint, fine), coarse, upper), crown);
}

vec3 wall_view_step(vec3 p, float t, vec2 span) {
	vec2 medium = wall_medium(p, 1.6 * smoothstep(3.5, 26.0, t));
	float crown = smoothstep(1.85, 8.2, p.y);
	float skin = WALL_SKIN_KM + min(max(p.y, 0.0), 2.0) * 0.047 + 0.31 * crown;
	float footprint = wall_step_footprint(t, span, p.y, crown);
	float step_km = min(span.y - t, max(footprint, 0.73 * (medium.x - skin)));
	float extinction = 24.0 / (1.0 + 8.0 * crown);
	float opacity = 1.0 - exp(-wall_density(medium, skin) * extinction * step_km);
	return vec3(step_km, t + min(0.5 * step_km, skin), opacity);
}

struct WallViewHit {
	vec2 body;
	vec2 fringe;
	float shading_km;
};

WallViewHit wall_cloud_hit(vec3 eye, vec3 ray, vec2 span) {
	vec2 near_cloud = vec2(0.0);
	float first_km = -1.0;
	float shading_moment = 0.0;
	float t = span.x, moment = 0.0, opacity = 0.0;
#ifdef CLOUD_COMPUTE
	t += cloud_jitter * wall_step_footprint(t, span, eye.y + ray.y * t, 0.0);
#endif
	for (int i = 0; i < WALL_CLOUD_STEPS; i++) {
		if (t >= span.y || opacity > 0.995) { break; }
		vec3 step_sample = wall_view_step(eye + ray * t, t, span);
		float at_km = step_sample.y;
		float weight = (1.0 - opacity) * step_sample.z;
		moment += weight * at_km;
		// The back of a thick bank should not move its lighting point into the space behind a front cloud.
		shading_moment += min(weight, max(0.0, WALL_LIGHT_FRONT_OPACITY - opacity)) * at_km;
		if (discharge_active() && weight > 0.00001) {
			if (first_km < 0.0) { first_km = at_km; }
			// Preserve the near fringe separately when a thin tongue stands in front of the bank.
			float near_weight = weight * (1.0 - smoothstep(0.045, 0.18, at_km - first_km));
			near_cloud += vec2(at_km, 1.0) * near_weight;
		}
		opacity += weight;
		t += step_sample.x;
	}
	float shading_km = shading_moment / max(min(opacity, WALL_LIGHT_FRONT_OPACITY), 0.00001);
	return WallViewHit(vec2(moment / max(opacity, 0.00001), opacity), near_cloud, shading_km);
}

vec3 wall_normal(vec3 p, float distance_km) {
	float relief = mix(0.045, 0.14, smoothstep(0.7, 16.0, distance_km));
	vec2 d = vec2(relief, -relief);
	float lod = 1.6 * smoothstep(3.5, 26.0, distance_km);
	vec3 grad = d.xyy * wall_field(p + d.xyy, lod) + d.yyx * wall_field(p + d.yyx, lod)
			+ d.yxy * wall_field(p + d.yxy, lod) + d.xxx * wall_field(p + d.xxx, lod);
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

float wall_sun_depth(vec3 p, vec3 source, float aloft) {
	vec2 probe_km = mix(1.0, 2.4, aloft) * WALL_SUN_PROBE_KM;
	float near_density = wall_density(wall_medium(p + source * probe_km.x, 0.75), 0.09);
	float far_density = wall_density(wall_medium(p + source * probe_km.y, 1.7), 0.19);
	return dot(vec2(near_density, far_density), WALL_SUN_OPTICAL_WEIGHT);
}

vec3 wall_cloud_radiance(vec3 p, vec3 ray, float distance_km, float opacity, CloudLighting light, out vec3 n) {
	light = wall_filtered_cloud_lighting(light, p, ray);
	vec3 q = wall_coordinates(p);
	n = wall_normal(p, distance_km);
	float aloft = smoothstep(1.45, 6.4, q.y);
	float optical_depth = wall_sun_depth(p + mix(0.035, 0.17, aloft) * n, light.source, aloft);
	float thin = 1.0 - abs(dot(n, ray));
	float open_sea = (1.0 - smoothstep(-0.45, 1.25, q.x)) * (1.0 - aloft);
	WallLightSample sample_light = WallLightSample(optical_depth, thin, 1.0 - smoothstep(0.35, 0.995, opacity), open_sea);
	vec3 daylight = wall_exterior_light(n, ray, light, sample_light, aloft);
	float edge_light = max(1.0 - smoothstep(0.02, 1.5, q.x), aloft * (0.64 + 0.36 * exp(-0.48 * optical_depth)));
	float haze = 1.0 - exp(-0.031 * distance_km);
	vec3 air = physical_atmosphere() ? receive_aerial_perspective(daylight, ray, distance_km)
			: mix(daylight, light.haze, haze * (0.48 + 0.22 * aloft));
	return mix(wall_underside_light(n, light.ambient), air, edge_light);
}

float wall_background_daylight(vec3 eye, vec3 ray) {
	if (cloud_wall_front.w <= 0.0) { return 1.0; }
	float local_sky = cloud_wall_daylight(eye.xz);
	float toward_clear = dot(ray.xz, cloud_wall_front.xy);
	if (toward_clear > 0.0 && local_sky < 1.0) {
		// Admit the open backdrop where the ray leaves the front. Cloud and rain opacity still occlude it.
		local_sky = max(local_sky, cloud_wall_daylight(eye.xz + ray.xz * WALL_SKY_OPENING_REACH_KM));
	}
	if (rain_field_enabled) { return local_sky; }
	float slope = abs(ray.y);
	if (slope >= 0.065) { return local_sky; }
	// A grazing ray beneath the low shelf still sees the distant rain column behind the front.
	float rain = cloud_wall_cover(eye.xz + ray.xz * WALL_CURTAIN_REACH_KM);
	float horizon = 1.0 - smoothstep(0.008, 0.065, slope);
	return min(local_sky, mix(1.0, 0.003, rain * horizon));
}

float wall_rain_density(vec3 p) {
	vec3 q = wall_coordinates(p);
	float cycle = cloud_wall_motion.z / CLOUD_WALL_LOOP_SECONDS;
	vec2 fetch = vec2(q.z * 0.080, q.x * 0.135) + cloud_wall_motion.w;
	float lanes = textureLod(vapor, fetch + cycle * vec2(1.0, -2.0), 1.0).r;
	float streaks = textureLod(vapor, fetch * vec2(6.8, 1.8) + vec2(0.19, -0.12) * q.y, 1.0).r;
	float fringe = smoothstep(0.15, 1.55, q.x + 1.1 * (lanes - 0.5));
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
		vec2 medium = wall_medium(p + offset * fraction, 0.75);
		float density = (1.0 - smoothstep(-0.12, 0.045, medium.x)) * medium.y;
		optical += density * (stops[i] - start) * (1.17 + 0.85 * smoothstep(0.06, 0.50, -medium.x));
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

vec4 cloud_wall_layer(vec3 eye, vec3 ray, float limit_km, bool sky_visible, out float depth_km) {
	vec2 span = wall_cloud_bounds(eye, ray, limit_km, sky_visible);
	WallViewHit hit = wall_cloud_hit(eye, ray, span);
	vec2 body = hit.body;
	vec2 rain = vec2(0.0);
	if (!rain_field_enabled) {
		float rain_limit = body.y > 0.0 ? min(limit_km, body.x) : limit_km;
		vec2 rain_span = wall_bounds(eye, ray, rain_limit, -0.42, 0.0);
		rain = wall_rain_hit(eye, ray, wall_halfspace(rain_span, WALL_RAIN_TOP_KM - eye.y, -ray.y));
	}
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
	if (discharge_active()) { emit_wall_discharge(color, wall_discharge_scatter(eye, ray, hit, rain, body_normal), cloud_wall_front.w); }
	return vec4(color, opacity) * cloud_wall_front.w;
}
