layout(local_size_x=16, local_size_y=8) in;
layout(rgba16f, set=0, binding=0) uniform readonly image2D scene;
layout(set=0, binding=1) uniform sampler2D scene_depth;
layout(rgba32f, set=0, binding=2) uniform writeonly image2D moments;
#ifndef COLOR_MOMENTS
layout(rg16f, set=0, binding=3) uniform writeonly image2D depth_range;
#endif
#ifndef BANDED_TILE
layout(rgba16f, set=0, binding=4) uniform writeonly image2D snapshot;
#endif
#ifdef PAIRED_WINDOWS
layout(rgba32f, set=0, binding=5) uniform writeonly image2D fine_moments;
#ifndef COLOR_MOMENTS
layout(rg16f, set=0, binding=6) uniform writeonly image2D fine_depth_range;
#endif
#endif
layout(push_constant, std430) uniform Window {
	ivec2 size;
	int radius;
	float fine_depth_limit;
	vec4 inverse_z;
#ifdef PAIRED_WINDOWS
	ivec4 fine_window;
#endif
#ifdef BANDED_TILE
	ivec4 band;
#endif
} w;

const ivec2 TILE = ivec2(16, 8);
// Each variant stays within 16 KiB of shared memory with its full halo.
#ifdef COLOR_MOMENTS
const int MAX_RADIUS = 12;
#else
const int MAX_RADIUS = 10;
#endif
const int LANES = TILE.x * TILE.y;
const int INPUT_CELLS = (TILE.x + MAX_RADIUS) * (TILE.y + MAX_RADIUS);
const int ROW_CELLS = TILE.x * (TILE.y + MAX_RADIUS);
shared vec4 source[INPUT_CELLS];
shared vec4 rows[ROW_CELLS];
#ifndef COLOR_MOMENTS
shared float depths[INPUT_CELLS];
shared uint bounds[ROW_CELLS];
#endif
shared uint fine_demand;
#ifdef PAIRED_WINDOWS
shared uint fine_centre_demand;
#endif

float view_distance(float raw) {
	vec4 z = w.inverse_z;
	return -(raw*z.x+z.y)/(raw*z.z+z.w);
}

bool uses_fine_moments(ivec2 pixel) {
	if (any(lessThan(pixel, ivec2(0))) || any(greaterThanEqual(pixel, w.size))) return false;
	float raw = texelFetch(scene_depth, pixel, 0).r;
	return raw > 0.0 && view_distance(raw) <= w.fine_depth_limit;
}

#ifndef PAIRED_WINDOWS
bool needs_fine_moments(ivec2 origin, ivec2 extent) {
	if (gl_LocalInvocationIndex == 0) fine_demand = 0u;
	barrier();
	// A consumer can address this tile's moments at its own pixel or one radius to the right or below.
	for (int slot = int(gl_LocalInvocationIndex); slot < extent.x * extent.y; slot += LANES) {
		ivec2 pixel = origin + ivec2(slot % extent.x, slot / extent.x) - w.radius;
		if (uses_fine_moments(pixel)) {
			atomicOr(fine_demand, 1u);
			break;
		}
	}
	barrier();
	return fine_demand != 0u;
}
#endif

void load_halo(ivec2 origin, ivec2 extent, bool write_snapshot, bool keep_depth) {
	for (int slot = int(gl_LocalInvocationIndex); slot < extent.x * extent.y; slot += LANES) {
		ivec2 xy = ivec2(slot % extent.x, slot / extent.x);
		ivec2 candidate = origin + xy - w.radius;
		ivec2 pixel = clamp(candidate, ivec2(0), w.size - 1);
		vec4 raw_color = imageLoad(scene, pixel);
#ifndef BANDED_TILE
		// Halo pixels belong to a neighbour. Exactly one workgroup publishes each source texel.
		if (write_snapshot && all(greaterThanEqual(xy, ivec2(w.radius))) && all(lessThan(candidate, w.size)))
			imageStore(snapshot, candidate, raw_color);
#endif
		vec3 pigment = sqrt(max(raw_color.rgb, vec3(0.0)));
		source[slot] = vec4(pigment, dot(pigment, pigment));
#if defined(PAIRED_WINDOWS) || !defined(COLOR_MOMENTS)
#ifdef PAIRED_WINDOWS
		if (!keep_depth && fine_centre_demand != 0u) continue;
#endif
		float raw = texelFetch(scene_depth, pixel, 0).r;
		float depth = view_distance(raw);
#ifndef COLOR_MOMENTS
		if (keep_depth) depths[slot] = depth;
#endif
#ifdef PAIRED_WINDOWS
		if (fine_centre_demand == 0u && raw > 0.0 && depth <= w.fine_depth_limit) atomicOr(fine_demand, 1u);
#endif
#endif
	}
}

void horizontal_moments(int stride, int radius, int offset, bool keep_depth) {
	for (int row = int(gl_LocalInvocationIndex); row < TILE.x * (TILE.y + radius); row += LANES) {
		int start = (row / TILE.x + offset) * stride + row % TILE.x + offset;
		vec4 sum = vec4(0.0);
#ifndef COLOR_MOMENTS
		vec2 limits = vec2(65504.0, 0.0);
#endif
		for (int i = 0; i <= radius; i++) {
			sum += source[start + i];
#ifndef COLOR_MOMENTS
			if (keep_depth) limits = vec2(min(limits.x, depths[start + i]), max(limits.y, depths[start + i]));
#endif
		}
		rows[row] = sum / float(radius + 1);
#ifndef COLOR_MOMENTS
		// The large-radius path stores its horizontal depth interval in an RG16F image.
		if (keep_depth) bounds[row] = packHalf2x16(limits);
#endif
	}
}

void store_quadrant(ivec2 pixel, int radius, bool keep_depth, bool fine) {
	ivec2 end = w.size;
#ifdef BANDED_TILE
	end.y = w.band.y;
#endif
	if (any(greaterThanEqual(pixel, end + radius))) return;
#ifdef BANDED_TILE
	pixel.y -= w.band.x;
#endif
	vec4 sum = vec4(0.0);
#ifndef COLOR_MOMENTS
	vec2 limits = vec2(65504.0, 0.0);
#endif
	int first = int(gl_LocalInvocationIndex);
	for (int i = 0; i <= radius; i++) {
		int row = first + TILE.x * i;
		sum += rows[row];
#ifndef COLOR_MOMENTS
		if (keep_depth) {
			vec2 extent = unpackHalf2x16(bounds[row]);
			limits = vec2(min(limits.x, extent.x), max(limits.y, extent.y));
		}
#endif
	}
	vec4 mean = sum / float(radius + 1);
	mean.a = max(0.0, mean.a - dot(mean.rgb, mean.rgb));
#ifdef PAIRED_WINDOWS
	if (fine) {
		imageStore(fine_moments, pixel, mean);
#ifndef COLOR_MOMENTS
		if (keep_depth) imageStore(fine_depth_range, pixel, vec4(limits, 0.0, 1.0));
#endif
		return;
	}
#endif
	imageStore(moments, pixel, mean);
#ifndef COLOR_MOMENTS
	if (keep_depth) imageStore(depth_range, pixel, vec4(limits, 0.0, 1.0));
#endif
}

#ifdef PAIRED_WINDOWS
void measure_windows(ivec2 origin, ivec2 extent) {
	if (gl_LocalInvocationIndex == 0u) {
		fine_demand = 0u;
		fine_centre_demand = uses_fine_moments(origin + TILE / 2) ? 1u : 0u;
	}
	barrier();
#ifdef COLOR_MOMENTS
	const bool keep_depth = false;
#else
	bool keep_depth = w.fine_window.y != 0;
#endif
	ivec2 pixel = origin + ivec2(gl_LocalInvocationID.xy);
	load_halo(origin, extent, true, keep_depth);
	barrier();
	horizontal_moments(extent.x, w.radius, 0, keep_depth);
	barrier();
	store_quadrant(pixel, w.radius, keep_depth, false);
	if (fine_centre_demand == 0u && fine_demand == 0u) return;
	// The far halo encloses the fine window. Reuse the row storage after all coarse consumers finish.
	barrier();
	int fine_radius = w.fine_window.x;
	horizontal_moments(extent.x, fine_radius, w.radius - fine_radius, keep_depth);
	barrier();
	store_quadrant(pixel, fine_radius, keep_depth, true);
}
#endif

void main() {
	ivec2 origin = ivec2(gl_WorkGroupID.xy) * TILE;
	ivec2 extent = TILE + w.radius;
#ifdef BANDED_TILE
	origin.y += w.band.x;
#endif
#ifdef PAIRED_WINDOWS
	measure_windows(origin, extent);
#else
	if (w.fine_depth_limit > 0.0 && !needs_fine_moments(origin, extent)) return;
	load_halo(origin, extent, w.fine_depth_limit == 0.0, true);
	barrier();
	horizontal_moments(extent.x, w.radius, 0, true);
	barrier();
	store_quadrant(origin + ivec2(gl_LocalInvocationID.xy), w.radius, true, false);
#endif
}
