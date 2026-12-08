const float KM_PER_METRE = 0.001;
const float DETAIL_WIND_EXCESS = 0.63;
const float DETAIL_UPDRAFT_RATIO = 0.35;
const float CLOUD_TOP_LEAN_KM = 0.79;
const float ROLL_RADIUS_KM = 0.26;
const float ROLL_PERIOD_SECONDS = 48.0;
const vec2 BANK_FREQUENCY_PER_KM = vec2(0.013, 0.023);
const float FAIR_BANK_SCALE = 0.65;
const float BANK_MASK_LOD = 3.0;
const vec3 EROSION_FREQUENCY_PER_KM = vec3(0.19, 0.24, 0.21);
const float EROSION_DENSITY = 0.20;
const vec2 EROSION_CONTRAST = vec2(0.22, 0.78);
const vec2 EROSION_EDGE_BAND = vec2(0.10, 0.55);
const float EROSION_BILLOW_GAIN = 0.28;
const vec2 SCUD_FAIR_HEIGHTS_KM = vec2(0.32, 0.62);
const vec2 SCUD_STORM_HEIGHTS_KM = vec2(0.28, 0.61);
const vec2 SCUD_PARENT_COVERAGE = vec2(0.48, 0.90);
const float SCUD_DRIFT_LAG = 0.30;
// Keep the painted moisture map fixed in its own frame when the wind turns.
const vec2 BANK_AXIS = normalize(vec2(0.021, -0.009));
const vec2 BANK_CROSS = vec2(-BANK_AXIS.y, BANK_AXIS.x);

vec2 cloud_drift_km() {
	// The material's local deck offset also moves the mammatus footprints. Detail uses wind alone.
	return cloud_drift + cloud_chart_origin_km;
}

vec2 scud_heights_km() {
	return mix(SCUD_FAIR_HEIGHTS_KM, SCUD_STORM_HEIGHTS_KM, squall);
}

float maritime_bank(vec2 advected_xz) {
	vec2 fetch = vec2(dot(advected_xz, BANK_AXIS), dot(advected_xz, BANK_CROSS));
	// Keep fair-weather gaps proportional to the smaller coastal cumulus groups.
	fetch /= mix(FAIR_BANK_SCALE, 1.0, squall);
	// Only the broad moisture field can seed a bank; erosion acts inside that footprint.
	float moisture = textureLod(vapor, fetch * BANK_FREQUENCY_PER_KM + vec2(0.31, 0.63), BANK_MASK_LOD).r;
	vec2 lee = (fetch - vec2(1.6, 2.7)) * vec2(0.78, 1.08);
	float opening = 1.0 - smoothstep(1.3, 5.8, length(lee));
	// A break in the background deck follows the storm's inflow flank.
	float scale = compact_cell ? 0.26 : 1.0;
	vec2 relative = (advected_xz + cloud_drift - storm_cell.xy) / scale - cell_axis * 13.0;
	float clearing = 1.0 - smoothstep(15.0, 35.0, length(relative));
	float inflow = clearing * storm_cell.z * (1.0 - anomaly);
	float bank = smoothstep(0.34, 0.65, moisture - 0.18 * opening * (1.0 - squall)
			+ 0.10 * squall - 0.04 * anomaly - 0.29 * inflow);
	if (!compact_cell && storm_cell.z > 0.001) {
		vec2 inlet = advected_xz + cloud_drift - storm_cell.xy - cell_axis * 20.0;
		bank *= 1.0 - 0.98 * storm_cell.z * (1.0 - smoothstep(23.0, 46.0, length(inlet)));
	}
	return bank;
}

vec2 shell_roots(vec3 eye_km, vec3 ray, float radius_km, float shell_height) {
	vec2 chart = eye_km.xz + cloud_chart_origin_km;
	float along = (radius_km + eye_km.y) * ray.y + dot(chart, ray.xz);
	float radial = (eye_km.y - shell_height) * (2.0 * radius_km + eye_km.y + shell_height)
			+ dot(chart, chart);
	float discriminant = along * along - radial;
	if (discriminant < 0.0) { return vec2(1.0, -1.0); }
	// The second root uses the product of the roots to retain precision for vertical rays.
	float far_root = -along - (along >= 0.0 ? 1.0 : -1.0) * sqrt(discriminant);
	if (far_root == 0.0) { return vec2(0.0); }
	float near_root = radial / far_root;
	return vec2(min(near_root, far_root), max(near_root, far_root));
}

vec2 cloud_ray_segment(vec3 eye_km, vec3 ray, vec2 heights, float range_km) {
	vec2 outer = shell_roots(eye_km, ray, CLOUD_CURVATURE_RADIUS_KM, heights.y);
	vec2 segment = vec2(max(0.0, outer.x), min(range_km, outer.y));
	// The mirrored observer sits under the sea and must see the same open sky.
	if (eye_km.y >= 0.0 && ray.y < 0.0) {
		vec2 sea = shell_roots(eye_km, ray, SEA_CURVATURE_RADIUS_KM, 0.0);
		if (sea.x >= 0.0 && sea.x <= sea.y) { segment.y = min(segment.y, sea.x); }
	}
	vec2 inner = shell_roots(eye_km, ray, CLOUD_CURVATURE_RADIUS_KM, heights.x);
	if (inner.x < inner.y && inner.y > segment.x) {
		if (inner.x <= segment.x) {
			segment.x = inner.y;
		} else if (inner.y >= segment.y) {
			segment.y = min(segment.y, inner.x);
		}
	}
	return segment;
}

float cloud_range_visibility(float distance_km, float range_km) {
	return 1.0 - smoothstep(0.75 * range_km, range_km, distance_km);
}

float cloud_step_distance(int index, float count, float span, float stretch) {
	float fraction = min(float(index) / count, 1.0);
	return span * mix(fraction, fraction * fraction, stretch);
}

vec2 cloud_step_interval(int index, float count, float span, float stretch) {
	// Long grazing rays still need small steps near the eye to resolve the nearest cloud edges.
	vec2 fraction = min(vec2(float(index), float(index + 1)) / count, vec2(1.0));
	return span * mix(fraction, fraction * fraction, stretch);
}

vec3 cloud_sample_position(vec3 eye_km, vec3 ray, float distance_km, vec2 drift_km) {
	vec2 chart = (eye_km.xz + cloud_chart_origin_km) + distance_km * ray.xz;
	float height = eye_km.y + distance_km * ray.y;
	// Evaluate the same shell as the ray bounds, before advecting the density field.
	float radius = CLOUD_CURVATURE_RADIUS_KM + height;
	float lateral_sq = dot(chart, chart);
	height += lateral_sq / (sqrt(radius * radius + lateral_sq) + radius);
	return vec3(chart.x - drift_km.x, height, chart.y - drift_km.y);
}

struct CloudWindShear {
	vec2 xz;
	float radius;
	float roll;
};

CloudWindShear cloud_wind_shear(vec3 point, float height) {
	// Bounded displacements turn the lobes over without continually stretching the noise.
	float roll = dot(point.xz, BANK_CROSS) * 1.64 + point.y * 1.31 - TAU * cloud_clock / ROLL_PERIOD_SECONDS;
	float cell = sin(dot(point.xz, BANK_AXIS) * 0.96 + point.y * 0.61);
	float radius = ROLL_RADIUS_KM * (0.52 + 0.48 * cell) * (1.0 + 0.48 * squall);
	point.xz -= cell_axis * CLOUD_TOP_LEAN_KM * height + BANK_CROSS * radius * cos(roll);
	return CloudWindShear(point.xz, radius, roll);
}

vec3 wind_sheared_shape(float altitude, CloudWindShear shear) {
	return vec3(shear.xz.x, altitude - shear.radius * sin(shear.roll), shear.xz.y);
}

vec3 wind_sheared_shape(vec3 point, float height) {
	return wind_sheared_shape(point.y, cloud_wind_shear(point, height));
}

float scud_density(vec3 point, vec2 bounds, vec2 drift_km, float shape_lod, float parent_bank) {
	float h = (point.y - bounds.x) / (bounds.y - bounds.x);
	if (h <= 0.0 || h >= 1.0 || parent_bank <= SCUD_PARENT_COVERAGE.x) { return 0.0; }
	vec2 gust = point.xz + SCUD_DRIFT_LAG * drift_km;
	vec2 fetch = vec2(dot(gust, BANK_AXIS), dot(gust, BANK_CROSS));
	vec3 uv = vec3(fetch.x * 0.16, point.y * 0.51, fetch.y * 0.26);
	float curl = sin(fetch.y * 2.5 + h - TAU * cloud_clock / ROLL_PERIOD_SECONDS);
	uv.y += 0.06 * curl;
	float rag = textureLod(billows, uv + vec3(0.46, 0.21, 0.78), shape_lod).r;
	float lobe = rag - mix(0.48, 0.39, squall);
	float fringe = abs(h * 2.0 - 1.0) + 0.18 * (0.5 - rag);
	return max(lobe - 0.12 * fringe * fringe, 0.0) * (1.0 - smoothstep(0.68, 1.0, fringe))
			* smoothstep(SCUD_PARENT_COVERAGE.x, SCUD_PARENT_COVERAGE.y, parent_bank) * (1.0 - 0.75 * anomaly);
}

float scud_density(vec3 point, vec2 bounds, vec2 drift_km, float shape_lod) {
	if (point.y <= bounds.x || point.y >= bounds.y) { return 0.0; }
	return scud_density(point, bounds, drift_km, shape_lod, maritime_bank(point.xz));
}

float erode_cloud_edge(vec3 advected_point, vec2 drift_km, float density, float erosion_lod) {
	if (density <= 0.0) { return 0.0; }
	// Independent advection lets the edges roll without stretching the bank over long sessions.
	vec3 slip = vec3(drift_km.x * DETAIL_WIND_EXCESS, length(drift_km) * DETAIL_UPDRAFT_RATIO,
			drift_km.y * DETAIL_WIND_EXCESS);
	float detail = textureLod(billows, (advected_point - slip) * EROSION_FREQUENCY_PER_KM, erosion_lod).g;
	float crisp = smoothstep(EROSION_CONTRAST.x, EROSION_CONTRAST.y, detail);
	float eroded = max(0.0, density - EROSION_DENSITY * (1.0 - crisp));
	// Reinforce dense billow puffs near the cloud rim without inflating wispy fringes or opaque cores.
	float edge_band = clamp(min((eroded - EROSION_EDGE_BAND.x) * 2.25, (0.95 - eroded) * 2.5), 0.0, 1.0);
	return eroded * (1.0 + EROSION_BILLOW_GAIN * (crisp - 0.5) * edge_band);
}

float erode_cloud_edge(vec3 advected_point, vec2 drift_km, float density) {
	return erode_cloud_edge(advected_point, drift_km, density, 0.0);
}
