#[compute]
#version 450
layout(local_size_x=16, local_size_y=8) in;
layout(rgba16f, set=0, binding=0) uniform readonly image2D scene;
layout(set=0, binding=1) uniform sampler2D scene_depth;
layout(rgba32f, set=0, binding=2) uniform writeonly image2D moments;
layout(rg16f, set=0, binding=3) uniform writeonly image2D depth_range;
layout(rgba16f, set=0, binding=4) uniform writeonly image2D snapshot;
layout(push_constant, std430) uniform Window {
	ivec2 size;
	int radius;
	float fine_depth_limit;
	vec4 inverse_z;
} w;

const ivec2 TILE = ivec2(16, 8);
// The ten-pixel halo keeps the 16×8 workgroup's shared arrays below 16 KiB.
const int MAX_RADIUS = 10;
const int LANES = TILE.x * TILE.y;
const int INPUT_CELLS = (TILE.x + MAX_RADIUS) * (TILE.y + MAX_RADIUS);
const int ROW_CELLS = TILE.x * (TILE.y + MAX_RADIUS);
shared vec4 source[INPUT_CELLS];
shared float depths[INPUT_CELLS];
shared vec4 rows[ROW_CELLS];
shared vec2 bounds[ROW_CELLS];
shared uint fine_demand;

float view_distance(float raw) {
	vec4 z = w.inverse_z;
	return -(raw*z.x+z.y)/(raw*z.z+z.w);
}

bool needs_fine_moments(ivec2 origin, ivec2 extent) {
	if (gl_LocalInvocationIndex == 0) fine_demand = 0;
	barrier();
	// A consumer can address this tile's moments at its own pixel or one radius to the right or below.
	for (int slot = int(gl_LocalInvocationIndex); slot < extent.x * extent.y; slot += LANES) {
		ivec2 pixel = origin + ivec2(slot % extent.x, slot / extent.x) - w.radius;
		if (any(lessThan(pixel, ivec2(0))) || any(greaterThanEqual(pixel, w.size))) continue;
		float raw = texelFetch(scene_depth, pixel, 0).r;
		if (raw > 0.0 && view_distance(raw) <= w.fine_depth_limit) {
			atomicOr(fine_demand, 1u);
			break;
		}
	}
	barrier();
	return fine_demand != 0u;
}

void load_halo(ivec2 origin, ivec2 extent) {
	for (int slot = int(gl_LocalInvocationIndex); slot < extent.x * extent.y; slot += LANES) {
		ivec2 xy = ivec2(slot % extent.x, slot / extent.x);
		ivec2 candidate = origin + xy - w.radius;
		ivec2 pixel = clamp(candidate, ivec2(0), w.size - 1);
		vec4 raw_color = imageLoad(scene, pixel);
		// Halo pixels belong to a neighbour. Exactly one workgroup publishes each source texel.
		if (w.fine_depth_limit == 0.0 && all(greaterThanEqual(xy, ivec2(w.radius))) && all(lessThan(candidate, w.size)))
			imageStore(snapshot, candidate, raw_color);
		vec3 pigment = sqrt(max(raw_color.rgb, vec3(0.0)));
		source[slot] = vec4(pigment, dot(pigment, pigment));
		float raw = texelFetch(scene_depth, pixel, 0).r;
		depths[slot] = view_distance(raw);
	}
}

void horizontal_moments(ivec2 extent) {
	for (int row = int(gl_LocalInvocationIndex); row < TILE.x * extent.y; row += LANES) {
		int start = (row / TILE.x) * extent.x + row % TILE.x;
		vec4 sum = vec4(0.0);
		vec2 limits = vec2(65504.0, 0.0);
		for (int i = 0; i <= w.radius; i++) {
			sum += source[start + i];
			limits = vec2(min(limits.x, depths[start + i]), max(limits.y, depths[start + i]));
		}
		rows[row] = sum / float(w.radius + 1);
		// The large-radius path stores its horizontal depth interval in an RG16F image.
		bounds[row] = unpackHalf2x16(packHalf2x16(limits));
	}
}

void store_quadrant(ivec2 pixel) {
	if (any(greaterThanEqual(pixel, w.size + w.radius))) return;
	vec4 sum = vec4(0.0);
	vec2 limits = vec2(65504.0, 0.0);
	int first = int(gl_LocalInvocationIndex);
	for (int i = 0; i <= w.radius; i++) {
		int row = first + TILE.x * i;
		sum += rows[row];
		limits = vec2(min(limits.x, bounds[row].x), max(limits.y, bounds[row].y));
	}
	vec4 mean = sum / float(w.radius + 1);
	mean.a = max(0.0, mean.a - dot(mean.rgb, mean.rgb));
	imageStore(moments, pixel, mean);
	imageStore(depth_range, pixel, vec4(limits, 0.0, 1.0));
}

void main() {
	ivec2 origin = ivec2(gl_WorkGroupID.xy) * TILE;
	ivec2 extent = TILE + w.radius;
	if (w.fine_depth_limit > 0.0 && !needs_fine_moments(origin, extent)) return;
	load_halo(origin, extent);
	barrier();
	horizontal_moments(extent);
	barrier();
	store_quadrant(origin + ivec2(gl_LocalInvocationID.xy));
}
