#include "res://world/weather/shore_impact/coast_impact.gdshaderinc"

uniform sampler2D coastal_wet_history : hint_default_black, repeat_disable, filter_nearest;
uniform mat4 wet_coast_from_world;
uniform float coastal_wet_clock = 0.0;
uniform bool coastal_wet_enabled = false;
uniform float coastal_tide_level = 0.0;
varying vec3 wet_coast_point;

void coat_with_seawater(float wet, inout vec3 pigment, inout float roughness) {
	pigment *= mix(1.0, 0.62, wet);
	roughness = mix(roughness, min(0.10, roughness), wet);
}

// A full film needs time to form even at the nozzle. Higher, more distant points are reached later.
const float WET_TOE_DELAY_S = 0.12;
const vec2 WET_SPREAD_MPS = vec2(1.8, 5.0);
const vec2 WET_ABSORPTION_S = vec2(0.30, 0.50);
const vec2 FILM_DRAIN_S = vec2(1.0, 7.0);
const int WET_HISTORY_SLOTS = 64;

vec2 deposited_seawater(float y, float distance_m, vec4 record, float rock_rise_m) {
	float age = coastal_wet_clock - record.x;
	float energy = record.z;
	float radius = int(record.w) == COAST_PILE ? 1.7 : mix(1.9, 3.8, energy);
	float reach = 1.0 - smoothstep(0.45, radius, distance_m);
	float limit = int(record.w) == COAST_WALL ? rock_rise_m : (int(record.w) == COAST_PILE ? 0.85 : 0.32);
	float rise = reach * mix(0.15, limit, energy);
	float height = y - record.y;
	float coverage = reach * smoothstep(-2.0, -1.0, height) * (1.0 - smoothstep(rise - 0.15, rise + 0.25, height));
	if (coverage <= 0.0 || age <= WET_TOE_DELAY_S) return vec2(0.0);
	// Invert the ascending branch of a ballistic jet to get the wall contact time at this height.
	float ascent = sqrt(2.0 / 9.81) * (sqrt(rise) - sqrt(max(0.0, rise - max(height, 0.0))));
	float local_age = age - WET_TOE_DELAY_S - distance_m / mix(WET_SPREAD_MPS.x, WET_SPREAD_MPS.y, energy) - ascent;
	float absorbed = smoothstep(0.0, mix(WET_ABSORPTION_S.x, WET_ABSORPTION_S.y, energy), local_age);
	float damp = coverage * absorbed * smoothstep(0.0, 0.45, energy) * (1.0 - smoothstep(1.5, ROCK_DRYING_S, age));
	return vec2(damp, damp * (1.0 - smoothstep(FILM_DRAIN_S.x, FILM_DRAIN_S.y, local_age)));
}

vec2 retained_seawater(vec3 p, ivec2 source, float rock_rise_m, int page_rows) {
	vec4 head = texelFetch(coastal_wet_history, source, 0);
	if (head.z <= 0.0 || p.y >= head.w) return vec2(0.0);
	int width = int(COAST_DOMAIN_M);
	float distance_m = length(p.xz + 0.5 * COAST_DOMAIN_M - (vec2(source) + 0.5));
	vec2 film = vec2(0.0);
	for (int i = 0; i < int(head.z); i++) {
		int slot = (int(head.y) - i + WET_HISTORY_SLOTS) % WET_HISTORY_SLOTS;
		int index = int(head.x) * WET_HISTORY_SLOTS + slot;
		int row = width + index / width;
		ivec2 pixel = ivec2(index % width + (row / page_rows) * width, row % page_rows);
		vec4 mark = texelFetch(coastal_wet_history, pixel, 0);
		if (coastal_wet_clock - mark.x >= ROCK_DRYING_S) break;
		film = max(film, deposited_seawater(p.y, distance_m, mark, rock_rise_m));
	}
	return film;
}

vec2 coast_wet_film(vec3 p, float rock_rise_m) {
	if (!coastal_wet_enabled || !has_coast_footprint(p.xz)) return vec2(0.0);
	int page_rows = textureSize(coastal_wet_history, 0).y;
	if (page_rows <= int(COAST_DOMAIN_M)) return vec2(0.0);
	vec2 grid = p.xz + 0.5 * (COAST_DOMAIN_M - 1.0);
	vec2 base = floor(grid);
	vec2 blend = fract(grid);
	vec2 wet = vec2(0.0);
	ivec2 owners[4];
	vec2 films[4];
	int distinct = 0;
	for (int i = 0; i < 4; i++) {
		vec2 corner = vec2(float(i % 2), float(i / 2));
		vec2 weight = mix(1.0 - blend, blend, corner);
		if (weight.x * weight.y <= 0.0) continue;
		vec4 footprint = coast_footprint(base + corner + 0.5);
		if (footprint.r == 0.0) continue;
		ivec2 owner = ivec2(base + corner + coast_source_offset(round(footprint.rg * 255.0)));
		int entry = 0;
		while (entry < distinct) {
			if (all(equal(owner, owners[entry]))) break;
			entry++;
		}
		if (entry == distinct) {
			owners[entry] = owner;
			films[entry] = retained_seawater(p, owner, rock_rise_m, page_rows);
			distinct++;
		}
		wet += weight.x * weight.y * films[entry];
	}
	return wet;
}

float seawater_film(vec3 p) {
	return coast_wet_film(p, 4.2).x;
}
