uniform sampler2D coastal_footprints : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D coastal_impacts : hint_default_black, repeat_disable, filter_nearest;
uniform vec2 shore_wave_heading = vec2(1.0, 0.0);

const float COAST_DOMAIN_M = 256.0;
const float COAST_OFFSET_BIAS = 128.0;
const float ISLET_OFFSET_BIAS = 64.0;
const float ISLET_CENTER_RANGE_M = 8.0;
const vec2 SHORE_FOAM_RADIUS_M = vec2(1.35, 3.5);
const int COAST_BEACH = 0;
const int COAST_WALL = 1;
const int COAST_PILE = 2;
const float ROCK_DRYING_S = 15.0;
const float SWASH_DURATION_S = 1.35;
const float RUNUP_APEX_PHASE = 0.53;
const float ROCK_WASH_DURATION_S = 0.80;
const float WALL_REBOUND_DURATION_S = 1.65;
const vec2 WALL_SHEET_HALF_WIDTH_M = vec2(0.70, 1.15);
const vec2 WALL_LATERAL_REACH_M = vec2(1.3, 2.4);
const vec2 WALL_FRONT_FADE_PHASE = vec2(0.11, 0.52);
const float WALL_SOURCE_INSET_M = 0.55;
const float WALL_OUTER_FADE_M = 0.30;

struct CoastContact {
	float age;
	float height;
	float energy;
	int kind;
	vec2 offset;
	vec2 outward;
	bool isolated_rock;
	vec2 rock_radius;
};

vec4 coast_footprint(vec2 center) {
	if (any(lessThan(center, vec2(0.0))) || any(greaterThanEqual(center, vec2(COAST_DOMAIN_M)))) return vec4(0.0);
	return textureLod(coastal_footprints, center / COAST_DOMAIN_M, 0.0);
}

CoastContact coast_contact_from_footprint(vec2 p, vec2 center, vec4 footprint, float clock) {
	CoastContact hit = CoastContact(0.0, 0.0, 0.0, COAST_BEACH, vec2(0.0), vec2(0.0), false, vec2(0.0));
	if (footprint.r == 0.0) return hit;
	vec2 encoded = round(footprint.rg * 255.0);
	hit.isolated_rock = encoded.x < 0.5 * (COAST_OFFSET_BIAS + ISLET_OFFSET_BIAS);
	vec2 source = center + encoded - vec2(hit.isolated_rock ? ISLET_OFFSET_BIAS : COAST_OFFSET_BIAS, COAST_OFFSET_BIAS);
	vec4 event = textureLod(coastal_impacts, source / COAST_DOMAIN_M, 0.0);
	hit.age = clock - event.r;
	hit.height = event.g;
	hit.energy = hit.age >= 0.0 ? event.b : 0.0;
	hit.kind = int(round(event.a));
	hit.offset = p + COAST_DOMAIN_M * 0.5 - source;
	vec2 direction = footprint.ba * 2.0 - 1.0;
	hit.outward = direction / max(length(direction), 0.001);
	if (hit.isolated_rock) hit.rock_radius = direction * ISLET_CENTER_RANGE_M;
	return hit;
}

CoastContact coast_event_in_cell(vec2 p, vec2 sample_point, float clock) {
	vec2 center = floor(sample_point + COAST_DOMAIN_M * 0.5) + 0.5;
	return coast_contact_from_footprint(p, center, coast_footprint(center), clock);
}

CoastContact coast_impact(vec2 p, float clock) {
	return coast_event_in_cell(p, p, clock);
}

float islet_breaker(CoastContact hit, vec2 heading, float breakup_m) {
	const float RUNOUT_S = 1.65;
	vec2 ray = hit.offset + hit.rock_radius;
	float distance_m = length(ray);
	float lee = 0.5 + 0.5 * dot(ray / max(distance_m, 0.001), heading);
	float progress = (hit.age - 0.44 * lee) / RUNOUT_S;
	if (progress <= 0.0 || progress >= 1.0) return 0.0;
	float radius = length(hit.rock_radius) + mix(SHORE_FOAM_RADIUS_M.x, SHORE_FOAM_RADIUS_M.y, hit.energy) * progress;
	float arc = 1.0 - smoothstep(0.12, 0.48, abs(distance_m - radius + breakup_m));
	return hit.energy * arc * smoothstep(0.0, 0.09, progress) * (1.0 - smoothstep(0.42, 1.0, progress));
}

float beach_runup_m(CoastContact hit, float progress) {
	float rise = clamp(progress / RUNUP_APEX_PHASE, 0.0, 1.0);
	float drain = smoothstep(RUNUP_APEX_PHASE, 1.0, progress);
	return mix(0.75, SHORE_FOAM_RADIUS_M.y, hit.energy) * rise * (2.0 - rise) * (1.0 - drain);
}

float beach_front(CoastContact hit, float breakup_m) {
	float t = hit.age / SWASH_DURATION_S;
	if (hit.energy <= 0.0 || hit.kind != COAST_BEACH || t < 0.0 || t >= 1.0) return 0.0;
	float inland = -dot(hit.offset, hit.outward);
	float along = abs(dot(hit.offset, vec2(-hit.outward.y, hit.outward.x)));
	float distance_m = abs(inland - beach_runup_m(hit, t) + breakup_m);
	float swath = (1.0 - smoothstep(1.0, 2.4, along)) * (1.0 - smoothstep(0.14, 0.76, distance_m));
	return hit.energy * swath * (1.0 - smoothstep(0.65, 1.0, t));
}

float wall_rebound(CoastContact hit) {
	float t = hit.age / WALL_REBOUND_DURATION_S;
	if (t <= 0.0 || t >= 1.0) return 0.0;
	float reach = mix(SHORE_FOAM_RADIUS_M.x, SHORE_FOAM_RADIUS_M.y, hit.energy);
	float sea_m = dot(hit.offset, hit.outward);
	float along_m = abs(dot(hit.offset, vec2(-hit.outward.y, hit.outward.x)));
	float spread = mix(WALL_LATERAL_REACH_M.x, WALL_LATERAL_REACH_M.y, hit.energy);
	float side = 1.0 - smoothstep(0.35 * spread, spread, along_m);
	float wet_side = smoothstep(-WALL_SOURCE_INSET_M, 0.0, sea_m) * (1.0 - smoothstep(reach - WALL_OUTER_FADE_M, reach, sea_m));
	// The rebound fans back out to sea. Its flanks trail the centre of the reflected front.
	float progress = 1.0 - (1.0 - t) * (1.0 - t);
	float front = reach * progress * mix(0.68, 1.0, side);
	float width = mix(WALL_SHEET_HALF_WIDTH_M.x, WALL_SHEET_HALF_WIDTH_M.y, t);
	float sheet = 1.0 - smoothstep(0.12, width, abs(sea_m - front));
	float pulse = smoothstep(0.0, WALL_FRONT_FADE_PHASE.x, t) * (1.0 - smoothstep(WALL_FRONT_FADE_PHASE.y, 1.0, t));
	return hit.energy * side * wet_side * sheet * pulse;
}

float coast_foam_supply(CoastContact hit) {
	if (hit.energy <= 0.0) return 0.0;
	if (hit.kind == COAST_WALL) return wall_rebound(hit);
	float duration = hit.kind == COAST_BEACH ? SWASH_DURATION_S : ROCK_WASH_DURATION_S;
	float t = hit.age / duration;
	if (t >= 1.0) return 0.0;
	float radius = mix(SHORE_FOAM_RADIUS_M.x, SHORE_FOAM_RADIUS_M.y, hit.energy);
	if (hit.kind == COAST_PILE) {
		float ring = abs(length(hit.offset) - mix(0.15, 1.65, t));
		return hit.energy * (1.0 - t) * (1.0 - smoothstep(0.10, 0.85, ring));
	}
	// Beach sources run inland with the advancing crest.
	vec2 offset = hit.offset + hit.outward * beach_runup_m(hit, t);
	float cross_shore = dot(offset, hit.outward);
	float along = dot(offset, vec2(hit.outward.y, -hit.outward.x));
	float d = length(vec2(cross_shore * 1.15, along * 0.85));
	return hit.energy * (1.0 - smoothstep(0.12, 1.0, t)) * (1.0 - smoothstep(0.35, radius, d));
}

// The filtered red channel only detects occupied neighbours. Source IDs are decoded at exact texel centres.
bool has_coast_foam_footprint(vec2 p) {
	vec2 grid = p + COAST_DOMAIN_M * 0.5;
	if (any(lessThan(grid, vec2(-0.5))) || any(greaterThan(grid, vec2(COAST_DOMAIN_M + 0.5)))) return false;
	return textureLod(coastal_footprints, grid / COAST_DOMAIN_M, 0.0).r > 0.0;
}

float coast_source_foam(CoastContact hit, float fleck, float lip, bool deposit) {
	if (hit.energy <= 0.0) return 0.0;
	if (hit.isolated_rock) return islet_breaker(hit, shore_wave_heading, 0.35 * fleck);
	if (deposit) return coast_foam_supply(hit);
	if (hit.kind == COAST_WALL) return wall_rebound(hit);
	return lip * beach_front(hit, 0.32 * fleck) * smoothstep(0.0, 0.38, hit.age);
}

float filtered_coast_foam(vec2 p, float clock, float fleck, float lip, bool deposit) {
	vec2 grid = p + COAST_DOMAIN_M * 0.5 - 0.5;
	vec2 base = floor(grid) + 0.5;
	vec2 blend = fract(grid);
	vec4 previous_owner = vec4(-1.0);
	float foam = 0.0, coverage = 0.0;
	for (int i = 0; i < 4; i++) {
		vec2 corner = vec2(float(i % 2), float(i / 2));
		vec2 weight = mix(1.0 - blend, blend, corner);
		if (weight.x * weight.y <= 0.0) continue;
		vec4 footprint = coast_footprint(base + corner);
		if (footprint.r == 0.0) continue;
		// Offsets in adjacent texels differ even when they name the very same impact.
		vec4 owner = vec4(round(footprint.rg * 255.0) + corner, footprint.ba);
		if (any(notEqual(owner, previous_owner))) {
			CoastContact hit = coast_contact_from_footprint(p, base + corner, footprint, clock);
			foam = coast_source_foam(hit, fleck, lip, deposit);
			previous_owner = owner;
		}
		coverage += weight.x * weight.y * foam;
	}
	return coverage;
}

float coast_foam_deposit(vec2 p, float clock) {
	if (!has_coast_foam_footprint(p)) return 0.0;
	return filtered_coast_foam(p, clock, 0.0, 0.0, true);
}

float coast_wet_cover(float y, CoastContact hit, float max_rise_m) {
	if (hit.energy <= 0.0 || hit.age >= ROCK_DRYING_S) return 0.0;
	float radius = hit.kind == COAST_PILE ? 1.7 : mix(1.9, 3.8, hit.energy);
	float reach = 1.0 - smoothstep(0.45, radius, length(hit.offset));
	float rise = mix(0.15, max_rise_m, hit.energy) * smoothstep(0.0, 0.45, hit.age);
	float top = hit.height + reach * rise;
	float vertical = 1.0 - smoothstep(top - 0.15, top + 0.25, y);
	vertical *= smoothstep(hit.height - 2.0, hit.height - 1.0, y);
	float retained = 1.0 - smoothstep(0.5, ROCK_DRYING_S, hit.age);
	return reach * vertical * retained * smoothstep(0.0, 0.45, hit.energy);
}

float coast_wet_cover(float y, CoastContact hit) {
	float max_rise_m = hit.kind == COAST_BEACH ? 0.32 : (hit.kind == COAST_PILE ? 0.85 : 4.2);
	return coast_wet_cover(y, hit, max_rise_m);
}
