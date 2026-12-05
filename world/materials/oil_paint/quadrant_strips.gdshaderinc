layout(local_size_x=64,local_size_y=1,local_size_z=1) in;
layout(set=0,binding=0) uniform sampler2D incoming_color;
layout(rgba32f,set=0,binding=2) uniform writeonly image2D moments;
#ifndef COLOR_MOMENTS
layout(set=0,binding=1) uniform sampler2D incoming_depth;
layout(rg16f,set=0,binding=3) uniform writeonly image2D depth_range;
#endif
layout(push_constant,std430) uniform Window {
	vec4 frame_radius_axis;
	vec4 inverse_z;
} w;

const int LANES=64;
const int MAX_RADIUS=96;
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
		vec3 pigment=sqrt(max(color.rgb,vec3(0.0)));
		color=vec4(pigment,dot(pigment,pigment));
#ifndef COLOR_MOMENTS
		vec4 z=w.inverse_z;
		float depth=-(z.x*extent.r+z.y)/(z.z*extent.r+z.w);
		extent=vec2(depth);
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
	if(vertical) mean.a=max(0.0,mean.a-dot(mean.rgb,mean.rgb));
	imageStore(moments,pixel,mean);
#ifndef COLOR_MOMENTS
	imageStore(depth_range,pixel,vec4(bounds,0.0,1.0));
#endif
}
