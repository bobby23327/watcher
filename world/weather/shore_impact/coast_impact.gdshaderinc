uniform sampler2D coastal_footprints : hint_default_black, repeat_disable, filter_nearest;
uniform sampler2D coastal_impacts : hint_default_black, repeat_disable, filter_nearest;

const float COAST_DOMAIN_M = 256.0;
const float COAST_OFFSET_BIAS = 128.0;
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
};

CoastContact coast_impact(vec2 p, float clock) {
	CoastContact hit = CoastContact(0.0, 0.0, 0.0, COAST_BEACH, vec2(0.0), vec2(0.0));
	vec2 grid = p + COAST_DOMAIN_M * 0.5;
	if (any(lessThan(grid, vec2(0.0))) || any(greaterThanEqual(grid, vec2(COAST_DOMAIN_M)))) return hit;
	vec2 center = floor(grid) + 0.5;
	vec4 footprint = textureLod(coastal_footprints, center / COAST_DOMAIN_M, 0.0);
	if (footprint.r == 0.0) return hit;
	vec2 source = center + round(footprint.rg * 255.0) - COAST_OFFSET_BIAS;
	vec4 event = textureLod(coastal_impacts, source / COAST_DOMAIN_M, 0.0);
	hit.age = clock - event.r;
	hit.height = event.g;
	hit.energy = hit.age >= 0.0 ? event.b : 0.0;
	hit.kind = int(round(event.a));
	hit.offset = grid - source;
	hit.outward = normalize(footprint.ba * 2.0 - 1.0);
	return hit;
}

float coast_foam_supply(CoastContact hit) {
	if (hit.energy <= 0.0) return 0.0;
	float duration = hit.kind == COAST_BEACH ? SWASH_DURATION_S : ROCK_WASH_DURATION_S;
	float t = hit.age / duration;
	if (t >= 1.0) return 0.0;
	float radius = mix(1.35, 3.5, hit.energy);
	vec2 offset = hit.offset;
	if (hit.kind == COAST_BEACH) {
		// The sheet leads toward dry sand as the crest runs up the beach.
		offset += hit.outward * (2.2 * t * hit.energy);
	} else if (hit.kind == COAST_PILE) {
		float ring = abs(length(offset) - mix(0.15, 1.65, t));
		return hit.energy * (1.0 - t) * (1.0 - smoothstep(0.10, 0.85, ring));
	}
	float cross_shore = dot(offset, hit.outward);
	float along = dot(offset, vec2(hit.outward.y, -hit.outward.x));
	float d = length(vec2(cross_shore * 1.15, along * 0.85));
	return hit.energy * (1.0 - smoothstep(0.12, 1.0, t)) * (1.0 - smoothstep(0.35, radius, d));
}

float coast_wet_cover(float y, CoastContact hit) {
	if (hit.energy <= 0.0 || hit.age >= ROCK_DRYING_S) return 0.0;
	float radius = hit.kind == COAST_PILE ? 1.7 : mix(1.9, 3.8, hit.energy);
	float reach = 1.0 - smoothstep(0.45, radius, length(hit.offset));
	float max_rise = hit.kind == COAST_BEACH ? 0.32 : (hit.kind == COAST_PILE ? 0.85 : 4.2);
	float rise = mix(0.15, max_rise, hit.energy) * smoothstep(0.0, 0.45, hit.age);
	float top = hit.height + reach * rise;
	float vertical = 1.0 - smoothstep(top - 0.15, top + 0.25, y);
	vertical *= smoothstep(hit.height - 2.0, hit.height - 1.0, y);
	float retained = 1.0 - smoothstep(0.5, ROCK_DRYING_S, hit.age);
	return reach * vertical * retained * smoothstep(0.0, 0.45, hit.energy);
}
