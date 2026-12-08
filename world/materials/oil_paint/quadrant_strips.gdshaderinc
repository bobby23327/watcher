layout(set=0,binding=0) uniform sampler2D incoming_color;
layout(rgba32f,set=0,binding=2) uniform writeonly image2D moments;
#ifndef COLOR_MOMENTS
layout(set=0,binding=1) uniform sampler2D incoming_depth;
layout(rg16f,set=0,binding=3) uniform writeonly image2D depth_range;
#endif
const int LANES = 64;
const int MAX_RADIUS = 96;

vec4 pigment_moment(vec4 color) {
	vec3 pigment = sqrt(max(color.rgb, vec3(0.0)));
	return vec4(pigment, dot(pigment, pigment));
}

float strip_distance(float raw, vec4 z) {
	return -(z.x * raw + z.y) / (z.z * raw + z.w);
}

vec4 finish_moment(vec4 mean) {
	mean.a = max(0.0, mean.a - dot(mean.rgb, mean.rgb));
	return mean;
}

#ifdef BANDED_STRIPS
#ifdef VERTICAL_STRIP
layout(push_constant, std430) uniform VerticalWindow {
	int frame_height;
	int radius;
	int first_row;
	int output_rows;
} w;

// Reduce the column count for the 96-pixel halo to stay within the shared-memory budget.
#ifdef WIDE_VERTICAL
layout(local_size_x=8, local_size_y=16) in;
const ivec2 TILE = ivec2(8, 16);
const int VERTICAL_RADIUS = MAX_RADIUS;
#else
layout(local_size_x=16, local_size_y=16) in;
const ivec2 TILE = ivec2(16, 16);
const int VERTICAL_RADIUS = 32;
#endif
const int TILE_LANES = TILE.x * TILE.y;
const int CELLS = TILE.x * (TILE.y + VERTICAL_RADIUS);
shared vec4 rows[CELLS];
#ifndef COLOR_MOMENTS
shared uint depths[CELLS];
#endif

void load_column_halo(ivec2 origin) {
	ivec2 scratch_size = textureSize(incoming_color, 0);
	for (int slot = int(gl_LocalInvocationIndex); slot < TILE.x * (TILE.y + w.radius); slot += TILE_LANES) {
		ivec2 sample_pixel = origin + ivec2(slot % TILE.x, slot / TILE.x);
		int row = clamp(sample_pixel.y + w.first_row - w.radius, 0, w.frame_height - 1);
		sample_pixel = ivec2(min(sample_pixel.x, scratch_size.x - 1), row % scratch_size.y);
		rows[slot] = texelFetch(incoming_color, sample_pixel, 0);
#ifndef COLOR_MOMENTS
		depths[slot] = packHalf2x16(texelFetch(incoming_depth, sample_pixel, 0).rg);
#endif
	}
}

void main() {
	ivec2 origin = ivec2(gl_WorkGroupID.xy) * TILE;
	load_column_halo(origin);
	barrier();
	ivec2 pixel = origin + ivec2(gl_LocalInvocationID.xy);
	ivec2 scratch_size = imageSize(moments);
	if (any(greaterThanEqual(pixel, ivec2(scratch_size.x, w.output_rows)))) return;
	vec4 sum = vec4(0.0);
#ifndef COLOR_MOMENTS
	vec2 bounds = vec2(65504.0, 0.0);
#endif
	int first = int(gl_LocalInvocationIndex);
	for (int i = 0; i <= w.radius; i++) {
		int slot = first + i * TILE.x;
		sum += rows[slot];
#ifndef COLOR_MOMENTS
		vec2 limits = unpackHalf2x16(depths[slot]);
		bounds = vec2(min(bounds.x, limits.x), max(bounds.y, limits.y));
#endif
	}
	pixel.y = (pixel.y + w.first_row) % scratch_size.y;
	imageStore(moments, pixel, finish_moment(sum / float(w.radius + 1)));
#ifndef COLOR_MOMENTS
	imageStore(depth_range, pixel, vec4(bounds, 0.0, 1.0));
#endif
}
#else
layout(push_constant, std430) uniform HorizontalWindow {
	int frame_width;
	int radius;
	int first_row;
	int ring_rows;
	vec4 inverse_z;
} w;

layout(local_size_x=64) in;
shared vec4 row[LANES + MAX_RADIUS];
#ifndef COLOR_MOMENTS
shared float depths[LANES + MAX_RADIUS];
#endif

void load_row_halo(ivec2 pixel, int lane) {
	for (int slot = lane; slot < LANES + w.radius; slot += LANES) {
		ivec2 sample_pixel = ivec2(clamp(pixel.x + slot - lane - w.radius, 0, w.frame_width - 1), pixel.y);
		row[slot] = pigment_moment(texelFetch(incoming_color, sample_pixel, 0));
#ifndef COLOR_MOMENTS
		depths[slot] = strip_distance(texelFetch(incoming_depth, sample_pixel, 0).r, w.inverse_z);
#endif
	}
}

void main() {
	int lane = int(gl_LocalInvocationID.x);
	ivec2 pixel = ivec2(gl_GlobalInvocationID.xy) + ivec2(0, w.first_row);
	load_row_halo(pixel, lane);
	barrier();
	if (pixel.x >= w.frame_width + w.radius) return;
	vec4 sum = vec4(0.0);
#ifndef COLOR_MOMENTS
	vec2 bounds = vec2(65504.0, 0.0);
#endif
	for (int i = 0; i <= w.radius; i++) {
		sum += row[lane + i];
#ifndef COLOR_MOMENTS
		float depth = depths[lane + i];
		bounds = vec2(min(bounds.x, depth), max(bounds.y, depth));
#endif
	}
	pixel.y %= w.ring_rows;
	imageStore(moments, pixel, sum / float(w.radius + 1));
#ifndef COLOR_MOMENTS
	imageStore(depth_range, pixel, vec4(bounds, 0.0, 1.0));
#endif
}
#endif
#else
layout(local_size_x=64,local_size_y=1,local_size_z=1) in;
layout(push_constant,std430) uniform Window {
	vec4 frame_radius_axis;
	vec4 inverse_z;
} w;

shared vec4 row[LANES+MAX_RADIUS];
#ifndef COLOR_MOMENTS
shared vec2 depths[LANES+MAX_RADIUS];
#endif

void load_sample(int slot,ivec2 pixel,bool vertical) {
	ivec2 limit=textureSize(incoming_color,0)-1;
	pixel=clamp(pixel,ivec2(0),limit);
	vec4 color=texelFetch(incoming_color,pixel,0);
#ifndef COLOR_MOMENTS
	vec2 extent=texelFetch(incoming_depth,pixel,0).rg;
#endif
	if (!vertical) {
		color=pigment_moment(color);
#ifndef COLOR_MOMENTS
		extent=vec2(strip_distance(extent.r,w.inverse_z));
#endif
	}
	row[slot]=color;
#ifndef COLOR_MOMENTS
	depths[slot]=extent;
#endif
}

void main() {
	int lane=int(gl_LocalInvocationID.x);
	int radius=int(w.frame_radius_axis.z);
	bool vertical=w.frame_radius_axis.w>0.5;
	ivec2 along=vertical?ivec2(0,1):ivec2(1,0);
	ivec2 pixel=along*(int(gl_WorkGroupID.x)*LANES+lane)+along.yx*int(gl_WorkGroupID.y);
	load_sample(lane,pixel-radius*along,vertical);
	for (int offset = LANES; lane + offset < LANES + radius; offset += LANES) {
		load_sample(lane + offset, pixel + (offset - radius) * along, vertical);
	}
	barrier();
	ivec2 extent=ivec2(w.frame_radius_axis.xy)+ivec2(radius,vertical?radius:0);
	if(any(greaterThanEqual(pixel,extent))) return;
	vec4 sum=vec4(0.0);
#ifndef COLOR_MOMENTS
	vec2 bounds=vec2(65504.0,0.0);
#endif
	for(int i=0;i<=radius;i++) {
		sum+=row[lane+i];
#ifndef COLOR_MOMENTS
		bounds=vec2(min(bounds.x,depths[lane+i].x),max(bounds.y,depths[lane+i].y));
#endif
	}
	vec4 mean=sum/float(radius+1);
	if(vertical) mean=finish_moment(mean);
	imageStore(moments,pixel,mean);
#ifndef COLOR_MOMENTS
	imageStore(depth_range,pixel,vec4(bounds,0.0,1.0));
#endif
}
#endif
