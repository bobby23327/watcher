uniform sampler2D coastal_footprints : hint_default_black, repeat_disable, filter_nearest;
uniform sampler2D coastal_impacts : hint_default_black, repeat_disable, filter_nearest;
uniform vec2 shore_wave_heading = vec2(1.0, 0.0);

const float COAST_DOMAIN_M = 256.0;
const float COAST_OFFSET_BIAS = 128.0;
const float ISLET_OFFSET_BIAS = 64.0;
const float ISLET_CENTER_RANGE_M = 8.0;
const vec2 SHORE_FOAM_RADIUS_M = vec2(1.35, 3.5);
const int COAST_BEACH = 0;
const int COAST_PILE = 2;
const float ROCK_DRYING_S = 15.0;
const float SWASH_DURATION_S = 1.35;
const float ROCK_WASH_DURATION_S = 0.80;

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

CoastContact coast_event_in_cell(vec2 p, vec2 sample_point, float clock) {
	CoastContact hit = CoastContact(0.0, 0.0, 0.0, COAST_BEACH, vec2(0.0), vec2(0.0), false, vec2(0.0));
	vec2 grid = sample_point + COAST_DOMAIN_M * 0.5;
	if (any(lessThan(grid, vec2(0.0))) || any(greaterThanEqual(grid, vec2(COAST_DOMAIN_M)))) return hit;
	vec2 center = floor(grid) + 0.5;
	vec4 footprint = textureLod(coastal_footprints, center / COAST_DOMAIN_M, 0.0);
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
	return mix(0.75, SHORE_FOAM_RADIUS_M.y, hit.energy) * (1.0 - (1.0 - progress) * (1.0 - progress));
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

float coast_foam_supply(CoastContact hit) {
	if (hit.energy <= 0.0) return 0.0;
	float duration = hit.kind == COAST_BEACH ? SWASH_DURATION_S : ROCK_WASH_DURATION_S;
	float t = hit.age / duration;
	if (t >= 1.0) return 0.0;
	float radius = mix(SHORE_FOAM_RADIUS_M.x, SHORE_FOAM_RADIUS_M.y, hit.energy);
	vec2 offset = hit.offset;
	if (hit.kind == COAST_BEACH) {
		// The sheet leads toward dry sand as the crest runs up the beach.
		offset += hit.outward * beach_runup_m(hit, t);
	} else if (hit.kind == COAST_PILE) {
		float ring = abs(length(offset) - mix(0.15, 1.65, t));
		return hit.energy * (1.0 - t) * (1.0 - smoothstep(0.10, 0.85, ring));
	}
	float cross_shore = dot(offset, hit.outward);
	float along = dot(offset, vec2(hit.outward.y, -hit.outward.x));
	float d = length(vec2(cross_shore * 1.15, along * 0.85));
	return hit.energy * (1.0 - smoothstep(0.12, 1.0, t)) * (1.0 - smoothstep(0.35, radius, d));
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
