const float RAIN_HISTORY_AGE_BASE = 12.0;
const float HISTORY_AGES_PER_CATEGORY = 4.0;

// A progressive reset traces one checkerboard phase. The other pixels stay pending, ages -4 to
// -1, until their own phase is traced; the resolve rebuilds them from the traced lattice meanwhile.
const float PENDING_HISTORY_AGE = -4.0;

bool pending_history(float age) {
	return age < 0.0;
}

bool rain_history(float age) {
	return age >= RAIN_HISTORY_AGE_BASE;
}

bool wall_history(float age) {
	return age >= 2.0 * HISTORY_AGES_PER_CATEGORY && !rain_history(age);
}

float history_anchor_km(vec3 geometry) {
	return rain_history(geometry.z) ? min(geometry.x, geometry.y) : geometry.x;
}

float half_distance_km(float distance_km) {
	return unpackHalf2x16(packHalf2x16(vec2(distance_km, 0.0))).x;
}

bool rain_end_visible(vec3 geometry, float scene_km) {
	// When the march was capped by opaque geometry, compare the original half depth.
	return geometry.x <= scene_km || geometry.y <= half_distance_km(scene_km);
}

#ifdef CLOUD_COMPACT_HISTORY
layout(set=0, binding=4) uniform usampler2D history_geometry;
layout(set=0, binding=7) uniform sampler2D history_shafts;

// Each nonnegative half depth is at most 128 km (0x5800).
// Deck and cell samples retain both complete half values. The unused upper range holds wall
// samples, dropping the two lowest half mantissa bits (under 0.4%) so all four ages still fit.
const uint DEPTH_CODES = 0x5801u;
const uint WALL_HISTORY_START = DEPTH_CODES * DEPTH_CODES * 8u;
const uint WALL_DEPTH_CODES = (DEPTH_CODES + 3u) >> 2;
const uint RAIN_HISTORY_START = WALL_HISTORY_START + WALL_DEPTH_CODES * WALL_DEPTH_CODES * 4u;
// Rain tests the whole integrated interval at silhouettes. This leaves about a metre of
// precision near the eye and preserves the full opaque depth for cuts at longer distances.
const float RAIN_LINEAR_LIMIT_KM = 1.0;
const uint RAIN_LINEAR_DEPTH_CODES = 1024u;
const uint RAIN_DISTANT_DEPTH_CODES = 128u;
const uint RAIN_DEPTH_CODES = RAIN_LINEAR_DEPTH_CODES + RAIN_DISTANT_DEPTH_CODES;
// 4 * RAIN_DEPTH_CODES * DEPTH_CODES = 103,813,632 of the 107,597,812 remaining codes.
// Pending pixels need no depth. Their four ages take the last codes, above every rain code.
const uint PENDING_HISTORY_START = 0xfffffffcu;

uint encode_rain_end(float distance_km) {
	if (distance_km <= RAIN_LINEAR_LIMIT_KM) {
		float index = ceil(distance_km / RAIN_LINEAR_LIMIT_KM * float(RAIN_LINEAR_DEPTH_CODES));
		return uint(clamp(index, 1.0, float(RAIN_LINEAR_DEPTH_CODES))) - 1u;
	}
	float fraction = log2(distance_km / RAIN_LINEAR_LIMIT_KM) / log2(CLOUD_VISIBLE_KM / RAIN_LINEAR_LIMIT_KM);
	float index = ceil(fraction * float(RAIN_DISTANT_DEPTH_CODES));
	return RAIN_LINEAR_DEPTH_CODES - 1u + uint(clamp(index, 1.0, float(RAIN_DISTANT_DEPTH_CODES)));
}

float decode_rain_end(uint code) {
	if (code < RAIN_LINEAR_DEPTH_CODES) {
		return RAIN_LINEAR_LIMIT_KM * float(code + 1u) / float(RAIN_LINEAR_DEPTH_CODES);
	}
	float fraction = float(code - RAIN_LINEAR_DEPTH_CODES + 1u) / float(RAIN_DISTANT_DEPTH_CODES);
	return RAIN_LINEAR_LIMIT_KM * exp2(fraction * log2(CLOUD_VISIBLE_KM / RAIN_LINEAR_LIMIT_KM));
}

uint encode_geometry(vec3 geometry) {
	if (pending_history(geometry.z)) { return PENDING_HISTORY_START + uint(geometry.z - PENDING_HISTORY_AGE); }
	uint halves = packHalf2x16(geometry.xy) & 0x7fff7fffu;
	if (rain_history(geometry.z)) {
		uint index = (halves >> 16) * RAIN_DEPTH_CODES + encode_rain_end(geometry.x);
		return RAIN_HISTORY_START + (index << 2) + (uint(geometry.z) & 3u);
	}
	if (geometry.z >= 8.0) {
		uint front = (halves & 0xffffu) >> 2;
		uint opaque = halves >> 18;
		return WALL_HISTORY_START + ((opaque * WALL_DEPTH_CODES + front) << 2) + (uint(geometry.z) & 3u);
	}
	uint index = (halves & 0xffffu) + (halves >> 16) * DEPTH_CODES;
	return (index << 3) | uint(geometry.z);
}

vec3 decode_geometry(uint code) {
	if (code >= PENDING_HISTORY_START) {
		return vec3(SKY_DEPTH_KM, SKY_DEPTH_KM, PENDING_HISTORY_AGE + float(code - PENDING_HISTORY_START));
	}
	if (code >= RAIN_HISTORY_START) {
		uint packed_rain = code - RAIN_HISTORY_START;
		uint rain_index = packed_rain >> 2;
		uint opaque = rain_index / RAIN_DEPTH_CODES;
		float end_km = decode_rain_end(rain_index - opaque * RAIN_DEPTH_CODES);
		return vec3(end_km, unpackHalf2x16(opaque).x, RAIN_HISTORY_AGE_BASE + float(packed_rain & 3u));
	}
	if (code >= WALL_HISTORY_START) {
		uint packed_wall = code - WALL_HISTORY_START;
		uint wall_index = packed_wall >> 2;
		uint opaque = wall_index / WALL_DEPTH_CODES;
		uint front = wall_index - opaque * WALL_DEPTH_CODES;
		return vec3(unpackHalf2x16((front << 2) | (opaque << 18)), float(8u + (packed_wall & 3u)));
	}
	uint index = code >> 3;
	uint opaque = index / DEPTH_CODES;
	uint front = index - opaque * DEPTH_CODES;
	return vec3(unpackHalf2x16(front | (opaque << 16)), float(code & 7u));
}

vec3 read_geometry(ivec2 pixel) {
	return decode_geometry(texelFetch(history_geometry, pixel, 0).r);
}

float read_shafts(ivec2 pixel) {
#ifdef CLOUD_COMPUTE
	const int slot = PREVIOUS_SHAFTS;
#else
	const int slot = CURRENT_SHAFTS;
#endif
	return shaft_history_available(slot) ? texelFetch(history_shafts, pixel, 0).r : 0.0;
}
#else
layout(set=0, binding=4) uniform sampler2D history_geometry;

float conservative_half_distance_km(float distance_km) {
	uint code = packHalf2x16(vec2(distance_km, 0.0));
	float rounded = unpackHalf2x16(code).x;
	return rounded < distance_km ? unpackHalf2x16(code + 1u).x : rounded;
}

vec3 read_geometry(ivec2 pixel) {
	return texelFetch(history_geometry, pixel, 0).xyz;
}

float read_shafts(ivec2 pixel) {
	return texelFetch(history_geometry, pixel, 0).w;
}
#endif
