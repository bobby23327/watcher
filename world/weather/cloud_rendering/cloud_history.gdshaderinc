#ifdef CLOUD_COMPACT_HISTORY
layout(set=0, binding=4) uniform usampler2D history_geometry;
layout(set=0, binding=7) uniform sampler2D history_shafts;

// Each nonnegative half depth is at most 128 km (0x5800).
// Their code pair and the three bits of cloud type/age fit in a single uint.
const uint DEPTH_CODES = 0x5801u;

uint encode_geometry(vec3 geometry) {
	uint halves = packHalf2x16(geometry.xy) & 0x7fff7fffu;
	uint index = (halves & 0xffffu) + (halves >> 16) * DEPTH_CODES;
	return (index << 3) | uint(geometry.z);
}

vec3 read_geometry(ivec2 pixel) {
	uint code = texelFetch(history_geometry, pixel, 0).r;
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
