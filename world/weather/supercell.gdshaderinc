// The local X axis points downwind at anvil height. All lengths are in kilometres.
#include "res://world/weather/rain_waterline.gdshaderinc"

uniform vec2 anvil_slip = vec2(0.0);
// Cloud scale, tower erosion, precipitation share and delayed shelf/anvil spread.
uniform vec4 storm_evolution = vec4(1.0, 0.0, 1.0, 0.0);
const vec3 CELL_MIN = vec3(-31.0, 0.12, -26.0);
const vec3 CELL_MAX = vec3(38.0, 17.8, 27.0);
const float CELL_SKIN_KM = 0.24;
const float CELL_MIN_STEP_KM = 0.095;
const float CELL_LIGHT_MIN_STEP_KM = 0.32;
const float SUPERCELL_FLOOR_KM = 0.30;
const float CELL_BASE_EROSION_KM = 16.0;
const float CELL_ANVIL_SPREAD_KM = 6.0;

uniform vec4 hp_forward = vec4(5.8, -4.6, 9.5, 6.8);
uniform vec4 hp_rear = vec4(-3.0, -7.0, 8.1, 5.7);
uniform vec4 hp_hook = vec4(-8.7, 0.8, 4.9, 7.0);

uniform int storm_neighbor_count = 0;
uniform vec4 storm_neighbor_cells[4];
uniform vec4 storm_neighbor_frames[4];
uniform vec4 storm_neighbor_evolution[4];
uniform vec4 storm_neighbor_forward[4];
uniform vec4 storm_neighbor_rear[4];
uniform vec4 storm_neighbor_hook[4];

struct ConvectiveCell {
    vec4 location;
    vec2 axis;
    vec2 slip;
    bool compact;
    vec4 evolution;
    vec4 forward_rain;
    vec4 rear_rain;
    vec4 hook_rain;
};

ConvectiveCell primary_storm() {
    return ConvectiveCell(storm_cell, cell_axis, anvil_slip, compact_cell, storm_evolution, hp_forward, hp_rear, hp_hook);
}

ConvectiveCell storm_at(int slot) {
    if (slot == 0) { return primary_storm(); }
    int i = slot - 1;
    vec4 frame = storm_neighbor_frames[i];
    vec4 rain = storm_neighbor_forward[i];
    return ConvectiveCell(storm_neighbor_cells[i], frame.xy, frame.zw, rain.z == 0.0,
            storm_neighbor_evolution[i], rain, storm_neighbor_rear[i], storm_neighbor_hook[i]);
}

vec3 cell_frame(ConvectiveCell cell, vec3 v) {
	return vec3(dot(v.xz, cell.axis), v.y, dot(v.xz, vec2(-cell.axis.y, cell.axis.x)));
}

vec3 cell_eye(ConvectiveCell cell, vec3 eye) {
	return cell_frame(cell, eye - vec3(cell.location.x, 0.0, cell.location.y));
}

vec3 cell_world_position(ConvectiveCell cell, vec3 local) {
    vec2 world = cell.location.xy + cell.axis * local.x + vec2(-cell.axis.y, cell.axis.x) * local.z;
    return vec3(world.x, local.y, world.y);
}

vec2 cell_bounds(ConvectiveCell cell, vec3 eye, vec3 ray) {
	vec3 sign_ray = mix(vec3(-1.0), vec3(1.0), greaterThanEqual(ray, vec3(0.0)));
	vec3 inv = sign_ray / max(abs(ray), vec3(0.00001));
	vec3 a = ((cell.compact ? vec3(-5.8, 0.01, -5.8) : CELL_MIN) - eye) * inv;
	vec3 b = ((cell.compact ? vec3(6.0, 6.7, 5.8) : CELL_MAX) - eye) * inv;
	vec3 lo = min(a, b), hi = max(a, b);
	return vec2(max(0.0, max(lo.x, max(lo.y, lo.z))), min(hi.x, min(hi.y, hi.z)));
}

float joined_clouds(float a, float b, float width) {
	float h = max(width - abs(a - b), 0.0) / width;
	return min(a, b) - 0.25 * width * h * h;
}

float anvil_distance(vec3 p, float billow) {
	vec2 footprint = (p.xz - vec2(6.4, -0.6)) / vec2(20.2, 13.4);
	float rim = length(footprint);
	float dome = (p.y - 12.35 - 0.52 * footprint.x - 0.28 * billow) / 3.28;
	return (length(vec2(rim, dome)) - 1.0) * 3.28 - 0.36 * billow;
}

// An open inflow side and a longer, bowed leading flank break the symmetry of the rotating base.
float shelf_radius(vec2 xz) {
	vec2 q = xz - vec2(1.7, 0.8);
	q.y -= 0.16 * q.x + 1.45 * sin(q.x * 0.14);
	return length(q * vec2(0.79, 0.96)) + 0.74 * sin(q.y * 0.19 + 0.2);
}

// Curved inflow streaks turn over beneath the shelf while the bands above slide around the tower.
vec2 underdraft(ConvectiveCell cell, vec2 xz) {
	vec2 flow = xz - cloud_clock * vec2(0.014, 0.005);
	float curl = textureLod(vapor, flow * 0.035 + cell.location.w * 0.17, 1.0).r;
	flow.y += (curl - 0.5) * 3.3 + 0.58 * sin(flow.x * 0.40);
	float phase = 1.8 * flow.y + 0.48 * flow.x - cloud_clock * 0.022;
	vec3 uv = vec3(flow.x * 0.15, 0.15 * cos(phase), flow.y * 0.22 + 0.09 * sin(phase));
	vec2 billow = textureLod(billows, uv + cell.location.w * 0.09, 0.0).rg;
	return vec2(smoothstep(0.20, 0.77, billow.r + 0.30 * (curl - 0.5)), billow.g);
}

// An elliptical cross-section gives each collar a rounded nose and a real undercut.
float collar_section(float radius, float altitude, float shoulder, vec2 thickness) {
	vec2 cross_section = vec2(radius - shoulder, altitude) / thickness;
	return (length(cross_section) - 1.0) * thickness.y;
}

vec3 rotating_inflow(vec3 p) {
	// A bounded vertical twist keeps the rising stream coherent through a long passage.
	float spin = cloud_clock * 0.0031 + p.y * 0.091 + 0.19 * sin(0.46 * p.y - cloud_clock * 0.029);
	float c = cos(spin), s = sin(spin);
	return vec3(c * p.x - s * p.z, p.y, s * p.x + c * p.z);
}

float shelf_distance(ConvectiveCell cell, vec3 p, float billow) {
	float r = shelf_radius(p.xz);
	float az = atan(p.z - 0.8, p.x - 1.69);
	float low_phase = az + 0.0039 * cloud_clock;
	float mid_phase = az + 0.0027 * cloud_clock;
	float bow = 0.78 * sin(az + 0.45) + 0.040 * p.x;
	float wave = sin(3.0 * low_phase + 0.23 * r) + 0.44 * sin(5.0 * low_phase - 0.39 * r);
	float inlet = smoothstep(-6.0, 12.0, p.x - 0.45 * p.z);
	float feeder = smoothstep(0.0, 1.0, sin(az - 0.44));
	float low_y = 3.35 + 0.81 * bow + 0.60 * wave + 0.76 * feeder + 0.48 * (1.0 - smoothstep(8.0, 19.0, r));
	float mid_y = 7.85 + 0.88 * bow + 1.16 * inlet - 1.12 * feeder + 0.95 * sin(2.0 * mid_phase - 0.17 * r);
	// Condensation rolls up the leading lip, then continues around the higher collar at a slower rate.
	low_y += 0.44 * sin(0.58 * r + 2.0 * low_phase - 0.049 * cloud_clock);
	mid_y += 0.38 * sin(0.46 * r + 3.0 * mid_phase - 0.033 * cloud_clock);
	float lo = collar_section(r, p.y - low_y, 8.7 + 0.94 * wave, vec2(8.9, 2.03));
	float mid_r = shelf_radius(p.xz - vec2(1.9, -0.70));
	float mid = collar_section(mid_r, p.y - mid_y, 9.9 + 1.26 * sin(2.0 * mid_phase), vec2(8.1, 2.51 + 0.42 * feeder));
	float base = joined_clouds(lo, mid, 0.78);
	if (p.y < 3.3) {
		float mask = 1.0 - smoothstep(12.0, 19.5, r);
		if (mask > 0.0) {
			vec2 eddy = underdraft(cell, p.xz);
			base += mask * (0.72 * (eddy.x - 0.5) + 0.29 * (eddy.y - 0.5));
		}
	}
	return base - billow * mix(0.35, 0.095, inlet);
}

float tower_fraction(float altitude_km) {
	return clamp((altitude_km - 1.0) / 11.0, 0.0, 1.0);
}

float tower_center_x(float height) {
	return -4.1 + 6.9 * height * height;
}

float tower_distance(vec3 p, float billow) {
	float h = tower_fraction(p.y);
	vec2 q = p.xz - vec2(tower_center_x(h), 1.6 * sin(h * PI));
	float azimuth = atan(q.y, q.x + 0.00001);
	float turn = cloud_clock * 0.011;
	float helix = sin(p.y * 2.8 + azimuth * 2.0 + turn + 0.55 * sin(3.0 * azimuth));
	float skirt = exp(-0.105 * (p.y - 3.0) * (p.y - 3.0));
	float radius = 7.8 + 3.1 * skirt + 1.45 * h + (0.48 + 0.75 * skirt) * helix;
	float flutes = 0.54 * sin(5.0 * azimuth + turn + p.y * 0.3);
	float wall = length(q * vec2(0.92, 1.0)) - radius - billow * 0.67 - flutes;
	float base = 0.85 + 0.14 * length(q) - 0.23 * billow;
	float tower = max(wall, max(base - p.y, p.y - 11.6));
	vec3 flank = p - vec3(-7.5 + 0.45 * p.y, 5.75, 9.0 + 0.75 * sin(0.64 * p.y - turn));
	float feeder = (length(flank / vec3(9.8, 5.30, 7.0)) - 1.0) * 5.3 - 0.90 * billow;
	return joined_clouds(tower, feeder, 1.3);
}

float cell_billow(ConvectiveCell cell, vec3 p) {
	vec2 noise = textureLod(billows, p * 0.059 + cell.location.w * 0.17, 0.0).rg;
	return (noise.r - 0.5) * 3.3 + (noise.g - 0.5) * 0.62;
}

float shower_distance(ConvectiveCell cell, vec3 p) {
	float billow = cell_billow(cell, (p - vec3(0.0, cloud_clock * 0.014, 0.0)) * 1.8) * 0.30;
	vec3 up = (p - vec3(0.28, 3.0, 0.0)) / vec3(1.7, 2.6, 1.5);
	float tower = (length(up) - 1.0) * 1.5;
	float flank = length((p - vec3(-1.25, 2.05, 0.42)) / vec3(1.55, 1.22, 1.16)) - 1.0;
	float cloud = max(joined_clouds(tower, flank, 0.44) - billow, 1.20 - 0.17 * billow - p.y);
#ifdef CLOUD_VIEW_LIGHTING
	if (rain_field_enabled) { return cloud; }
#endif
	vec2 tilt = cell_frame(cell, vec3(rain_slope.x, 0.0, rain_slope.y)).xz;
	vec2 offset = p.xz - tilt * max(0.0, 1.2 - p.y);
	float shaft = max(length(offset) - 1.37 - 0.22 * billow, p.y - 1.25);
	return min(cloud, shaft + (1.0 - cell.evolution.z) * 1.75);
}

vec3 cell_shape_position(vec3 p, float scale) {
	if (scale < 1.0) {
		vec3 cloud_base = vec3(0.0, 1.2, 0.0);
		p = cloud_base + (p - cloud_base) / scale;
	}
	return p;
}

float supercell_distance(ConvectiveCell cell, vec3 p) {
	vec3 rising = rotating_inflow(p);
	rising.y -= cloud_clock * 0.032;
	vec3 ice = p - vec3(cell.slip.x, 0.0, cell.slip.y);
	float billow = cell_billow(cell, rising);
	float shelf = shelf_distance(cell, p, billow) + 4.5 * cell.evolution.w;
	float base = joined_clouds(shelf, tower_distance(p, billow), 2.0) + CELL_BASE_EROSION_KM * cell.evolution.y;
	float anvil = anvil_distance(p, cell_billow(cell, ice)) + CELL_ANVIL_SPREAD_KM * cell.evolution.w;
	return max(SUPERCELL_FLOOR_KM - p.y, joined_clouds(base, anvil, 2.0));
}

float cell_distance(ConvectiveCell cell, vec3 p) {
	float scale = cell.evolution.x;
	p = cell_shape_position(p, scale);
	return (cell.compact ? shower_distance(cell, p) : supercell_distance(cell, p)) * scale;
}

bool saturated_supercell_core(ConvectiveCell cell, vec3 p, float scale) {
	// RG8 billows bound the relief to ±1.96 km. Within the tower core |q| is below 4.68 km,
	// which keeps the wall, base and top below -0.60 km even at their highest relief.
	const vec2 tower_altitude_km = vec2(2.6, 10.9);
	const vec2 tower_half_extent_km = vec2(3.1, 2.7);
	const float tower_ceiling_km = -0.60;
	float tower_bound = (tower_ceiling_km + CELL_BASE_EROSION_KM * cell.evolution.y) * scale;
	if (tower_bound <= -CELL_SKIN_KM && p.y >= tower_altitude_km.x && p.y <= tower_altitude_km.y) {
		vec2 from_center = p.xz - vec2(tower_center_x(tower_fraction(p.y)), 0.8);
		if (all(lessThanEqual(abs(from_center), tower_half_extent_km))) { return true; }
	}
	// At the anvil core the perturbed ellipsoid has radius below 0.63, including the vertical billow shift.
	const vec3 anvil_center_km = vec3(6.4, 12.35, -0.6);
	const vec3 anvil_half_extent_km = vec3(6.0, 0.8, 4.0);
	const float anvil_ceiling_km = -0.50;
	float anvil_bound = (anvil_ceiling_km + CELL_ANVIL_SPREAD_KM * cell.evolution.w) * scale;
	return anvil_bound <= -CELL_SKIN_KM && all(lessThanEqual(abs(p - anvil_center_km), anvil_half_extent_km));
}

float cell_march_field(ConvectiveCell cell, vec3 p, float remaining_km, float min_step_km) {
	float scale = cell.evolution.x;
	p = cell_shape_position(p, scale);
	if (cell.compact) { return shower_distance(cell, p) * scale; }
	if (scale > 0.0) {
		float floor_field = (SUPERCELL_FLOOR_KM - p.y) * scale;
		// An empty sample only has a known step when the remaining interval already clips it.
		if (floor_field >= CELL_SKIN_KM && remaining_km <= min_step_km) { return CELL_SKIN_KM; }
		// A fully saturated sample takes the original minimum step in both marches.
		if (floor_field <= -CELL_SKIN_KM && saturated_supercell_core(cell, p, scale)) { return -CELL_SKIN_KM; }
	}
	return supercell_distance(cell, p) * scale;
}

const vec3 RAIN_CORE_KM = vec3(0.0, 1.40, -2.0);
const vec3 RAIN_AXES_KM = vec3(22.0, 7.0, 19.0);

float incoming_optical_depth(ConvectiveCell cell, vec3 p, vec3 toward) {
	vec2 bounds = cell_bounds(cell, p, toward);
	float t = bounds.x, optical = 0.0;
	for (int i = 0; i < 48; i++) {
		if (t >= bounds.y || optical > 7.0) { break; }
		float field = cell_march_field(cell, p + toward * t, bounds.y - t, CELL_LIGHT_MIN_STEP_KM);
		float density = 1.0 - smoothstep(-CELL_SKIN_KM, CELL_SKIN_KM, field);
		float step_km = min(bounds.y - t, max(CELL_LIGHT_MIN_STEP_KM + 0.52 * density, (field - CELL_SKIN_KM) * 0.72));
		optical += density * step_km * 1.16;
		t += step_km;
	}
	return optical;
}

float incoming_light(ConvectiveCell cell, vec3 p, vec3 toward) {
	return exp(-incoming_optical_depth(cell, p, toward));
}

vec2 core_tilt(ConvectiveCell cell) { return cell_frame(cell, vec3(rain_slope.x, 0.0, rain_slope.y)).xz + vec2(0.55, -0.16); }

vec3 slant_to_core(vec3 p, vec2 tilt) {
	return vec3(p.x + tilt.x * p.y, p.y, p.z + tilt.y * p.y) / RAIN_AXES_KM;
}

vec2 rain_chord(vec3 o, vec3 d) {
	float dd = dot(d, d), middle = -dot(o, d) / dd;
	vec3 closest = o + middle * d;
	float chord = 1.0 - dot(closest, closest);
	if (chord <= 0.0) { return vec2(0.0); }
	float half_span = sqrt(chord / dd);
	return vec2(middle - half_span, middle + half_span);
}

float rain_lobe(vec2 p, vec4 lobe) {
	vec2 q = (p - lobe.xy) / lobe.zw;
	return 1.0 - smoothstep(0.22, 1.0, dot(q, q));
}

float hp_rain_density(ConvectiveCell cell, vec3 q) {
	vec3 local = q * RAIN_AXES_KM + RAIN_CORE_KM;
	float wet = max(rain_lobe(local.xz, cell.forward_rain), max(rain_lobe(local.xz, cell.rear_rain), rain_lobe(local.xz, cell.hook_rain)));
	float below_cloud = 1.0 - smoothstep(3.0, 4.6, local.y);
	if (wet <= 0.0 || below_cloud <= 0.0) { return 0.0; }
	float streak = textureLod(vapor, local.xz * vec2(0.21, 0.079) + cloud_clock * vec2(0.0013, -0.00051), 0.0).r;
	return wet * below_cloud * mix(0.42, 1.9, smoothstep(0.28, 0.72, streak));
}

// The offshore storm can still be visible beyond the background deck's draw distance.
const float STORM_RAIN_RANGE_KM = 112.0;

// Accumulate only droplets between the sea and the nearest opaque cloud surface.
vec2 core_rain(ConvectiveCell cell, vec3 eye, vec3 ray, float limit_km) {
	float precipitation = cell.location.z * cell.evolution.z;
	float above_sea = eye.y - rain_sea_level_m * KM_PER_METRE;
	if (!legacy_precipitation_enabled || cell.compact || precipitation < 0.001 || (above_sea < 0.0 && ray.y <= 0.0)) { return vec2(0.0); }
	vec2 tilt = core_tilt(cell);
	vec3 o = slant_to_core(eye - RAIN_CORE_KM, tilt), d = slant_to_core(ray, tilt);
	vec2 span = rain_chord(o, d);
	span = vec2(max(0.0, span.x), min(span.y, limit_km));
	if (ray.y < 0.0) { span.y = min(span.y, -above_sea / ray.y); }
	if (above_sea < 0.0) { span.x = max(span.x, -above_sea / ray.y); }
	if (span.y <= span.x) { return vec2(0.0); }
	int count = int(clamp(ceil((span.y - span.x) / 0.85), 6.0, 32.0));
	float step_km = (span.y - span.x) / float(count), optical = 0.0, moment = 0.0;
	for (int i = 0; i < count; i++) {
		float t = span.x + (float(i) + 0.5) * step_km;
		vec3 q = o + d * t;
		float depth = hp_rain_density(cell, q) * step_km;
		moment += exp(-optical) * (1.0 - exp(-depth)) * t;
		optical += depth;
		if (optical > 7.0) { break; }
	}
	float a = 1.0 - exp(-optical);
	return vec2(moment / max(a, 0.00001), a * precipitation * (1.0 - anomaly));
}

#ifdef CLOUD_VIEW_LIGHTING
vec3 cell_discharge_light(ConvectiveCell cell, vec3 p, vec3 ray) {
	vec3 world = cell_world_position(cell, p);
	float received = 0.0;
	for (int slot = 0; slot <= storm_flash_count; slot++) {
		vec4 source = discharge_source(slot);
		vec3 offset = source.xyz - world;
		float strength = discharge_strength(slot, offset, source.w);
		if (strength <= 0.0001) { continue; }
		vec3 local = cell_frame(cell, offset);
		float near_cloud = 1.0 - smoothstep(-CELL_SKIN_KM, CELL_SKIN_KM, cell_distance(cell, p + 0.18 * local));
		float far_cloud = 1.0 - smoothstep(-CELL_SKIN_KM, CELL_SKIN_KM, cell_distance(cell, p + 0.67 * local));
		float column = length(offset) * (0.55 * near_cloud + 0.75 * far_cloud) * cell.location.z;
		float optical = max(column, deck_flash_depth(world, offset));
		received += strength * discharge_transmission(optical) * discharge_phase(ray, local, optical);
	}
	return DISCHARGE_TINT * received;
}
#endif

struct CellViewStep {
	float length_km;
	float opacity;
};

CellViewStep cell_view_step(ConvectiveCell cell, vec3 p, float remaining_km, float opacity) {
	float field = cell_march_field(cell, p, remaining_km, CELL_MIN_STEP_KM);
	float step_km = min(remaining_km, max(CELL_MIN_STEP_KM, (field - CELL_SKIN_KM) * 0.62));
	float density = 1.0 - smoothstep(-CELL_SKIN_KM, CELL_SKIN_KM, field);
	float extinction = cell.compact ? mix(0.32, 6.5, smoothstep(0.98, 1.38, p.y)) : 6.5;
	float weight = (1.0 - opacity) * (1.0 - exp(-density * extinction * step_km));
	return CellViewStep(step_km, weight);
}

float cell_view_sample_km(int index, float distance_km, float end_km) {
#ifdef CLOUD_COMPUTE
	// The first density probe is jittered within the clipped step.
	if (index == 0) { return distance_km + cloud_jitter * min(CELL_MIN_STEP_KM, end_km - distance_km); }
#endif
	return distance_km;
}

// Return an opacity-weighted first surface and optical coverage. Both renderers march the same skin.
vec2 trace_cell_volume(ConvectiveCell cell, vec3 eye, vec3 ray, float limit_km, out vec3 flash) {
	flash = vec3(0.0);
	float strength = cell.location.z * (1.0 - anomaly);
	if (strength < 0.001) { return vec2(0.0); }
	vec2 bounds = cell_bounds(cell, eye, ray);
	float end_km = min(bounds.y, limit_km);
	float distance_km = bounds.x, depth = 0.0, opacity = 0.0;
	vec4 incident = vec4(0.0, 0.0, 0.0, -1.0);
	for (int i = 0; i < 112; i++) {
		if (distance_km >= end_km || opacity > 0.992) { break; }
		float sample_km = cell_view_sample_km(i, distance_km, end_km);
		vec3 p = eye + ray * sample_km;
		CellViewStep step_sample = cell_view_step(cell, p, end_km - distance_km, opacity);
#ifdef CLOUD_VIEW_LIGHTING
		if (step_sample.opacity > 0.0001 && discharge_active()) {
			if (sample_km - incident.w > CELL_SKIN_KM) {
				incident = vec4(cell_discharge_light(cell, p, ray), sample_km);
			}
			flash += step_sample.opacity * incident.rgb;
		}
#endif
		depth += sample_km * step_sample.opacity;
		opacity += step_sample.opacity;
		distance_km += step_sample.length_km;
	}
	return vec2(depth / max(opacity, 0.00001), opacity * strength);
}

vec2 trace_cell(ConvectiveCell cell, vec3 eye, vec3 ray) {
	vec3 unused_flash;
	return trace_cell_volume(cell, eye, ray, STORM_RAIN_RANGE_KM, unused_flash);
}

float cell_transmission(ConvectiveCell cell, vec3 world, vec3 direction) {
    if (cell.location.z <= 0.001) { return 1.0; }
    vec3 eye = cell_eye(cell, world), ray = cell_frame(cell, direction);
    return (1.0 - trace_cell(cell, eye, ray).y) * (1.0 - core_rain(cell, eye, ray, STORM_RAIN_RANGE_KM).y);
}

float multi_cell_transmission(vec3 world, vec3 direction) {
    float transmission = cell_transmission(primary_storm(), world, direction);
    for (int i = 0; i < storm_neighbor_count; i++) {
        if (transmission < 0.001) { break; }
        transmission *= cell_transmission(storm_at(i + 1), world, direction);
    }
    return transmission;
}

float cell_distance(vec3 p) { return cell_distance(primary_storm(), p); }

float incoming_light(vec3 p, vec3 toward) { return incoming_light(primary_storm(), p, toward); }

vec2 core_rain(vec3 eye, vec3 ray, float limit_km) { return core_rain(primary_storm(), eye, ray, limit_km); }

vec3 cell_eye(vec3 eye) { return cell_eye(primary_storm(), eye); }

vec3 cell_frame(vec3 v) { return cell_frame(primary_storm(), v); }

vec2 trace_cell(vec3 eye, vec3 ray) { return trace_cell(primary_storm(), eye, ray); }

vec2 core_tilt() { return core_tilt(primary_storm()); }

vec2 cell_bounds(vec3 eye, vec3 ray) { return cell_bounds(primary_storm(), eye, ray); }
