#ifdef CLOUD_COMPACT_HISTORY
layout(set=0, binding=4) uniform usampler2D history_geometry;
layout(set=0, binding=7) uniform sampler2D history_shafts;

// Each nonnegative half depth is at most 128 km (0x5800).
// Deck and cell samples retain both complete half values. The unused upper range holds wall
// samples, dropping the two lowest half mantissa bits (under 0.4%) so all four ages still fit.
const uint DEPTH_CODES = 0x5801u;
const uint WALL_HISTORY_START = DEPTH_CODES * DEPTH_CODES * 8u;
const uint WALL_DEPTH_CODES = (DEPTH_CODES + 3u) >> 2;

uint encode_geometry(vec3 geometry) {
	uint halves = packHalf2x16(geometry.xy) & 0x7fff7fffu;
	if (geometry.z >= 8.0) {
		uint front = (halves & 0xffffu) >> 2;
		uint opaque = halves >> 18;
		return WALL_HISTORY_START + ((opaque * WALL_DEPTH_CODES + front) << 2) + (uint(geometry.z) & 3u);
	}
	uint index = (halves & 0xffffu) + (halves >> 16) * DEPTH_CODES;
	return (index << 3) | uint(geometry.z);
}

vec3 read_geometry(ivec2 pixel) {
	uint code = texelFetch(history_geometry, pixel, 0).r;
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

float read_shafts(ivec2 pixel) {
	return view_lighting.y > 0.0 ? texelFetch(history_shafts, pixel, 0).r : 0.0;
}
#else
layout(set=0, binding=4) uniform sampler2D history_geometry;

vec3 read_geometry(ivec2 pixel) {
	return texelFetch(history_geometry, pixel, 0).xyz;
}

float read_shafts(ivec2 pixel) {
	return texelFetch(history_geometry, pixel, 0).w;
}
#endif
