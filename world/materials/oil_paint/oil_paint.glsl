#[compute]
#version 450
layout(local_size_x=8, local_size_y=8, local_size_z=1) in;
layout(set=0,binding=0) uniform sampler2D scene;
layout(set=0,binding=1) uniform sampler2D depth_buffer;
layout(set=0,binding=2) uniform sampler2D brush_tile;
layout(rgba16f,set=0,binding=3) uniform writeonly image2D destination;

layout(set=0,binding=4) uniform sampler2D quadrants;
layout(set=0,binding=5) uniform sampler2D quadrant_depth;

layout(push_constant, std430) uniform Settings {
	float strength;
	float radius;
	float elongation;
	float angle;
	float follow;
	float fusion;
	float tolerance;
	float outline;
	float levels;
	float poster;
	float saturation;
	float warmth;
	float tile_size;
	float relief;
	float broken;
	float weave;
	float glare;
	float near_keep;
	float fade_span;
	float depth_guard;
	float form_keep;
	float haze_keep;
	float haze_reach;
	float split;
	float algorithm;
	float padding0;
	float padding1;
	float padding2;
	vec4 inverse_projection_z;
} p;

const vec3 LUMA = vec3(0.2126,0.7152,0.0722);
const float REFERENCE_HEIGHT = 1080.0;
// Centre and symmetric pairs keep a brush stroke centred on a moving silhouette.
const vec2 TAPS[12] = vec2[](
	vec2(0.32,0.0),vec2(-0.32,0.0),vec2(0.72,0.0),vec2(-0.72,0.0),
	vec2(1.0,0.15),vec2(-1.0,-0.15),vec2(0.58,0.77),vec2(-0.58,-0.77),
	vec2(0.40,-0.86),vec2(-0.40,0.86),vec2(0.0,1.0),vec2(0.0,-1.0));

float distance_at(vec2 uv) {
	float reverse_z = textureLod(depth_buffer,uv,0.0).r;
	vec4 z = p.inverse_projection_z;
	return -(reverse_z*z.x+z.y)/(reverse_z*z.z+z.w);
}

vec3 pigment_at(vec2 uv) {
	return sqrt(max(textureLod(scene,uv,0.0).rgb,vec3(0.0)));
}

vec2 local_gradient(vec2 uv, vec2 pixel) {
	vec2 dx = vec2(pixel.x,0.0);
	vec2 dy = vec2(0.0,pixel.y);
	return vec2(dot(pigment_at(uv+dx)-pigment_at(uv-dx),LUMA),
			dot(pigment_at(uv+dy)-pigment_at(uv-dy),LUMA));
}

mat2 brush_axes(vec2 grad) {
	float angle = radians(p.angle);
	vec2 fixed_axis = vec2(cos(angle),sin(angle));
	vec2 tangent = vec2(-grad.y,grad.x)/max(length(grad),0.00001);
	if (dot(fixed_axis,tangent)<0.0) tangent = -tangent;
	float contour = p.follow*smoothstep(0.004,0.10,length(grad));
	vec2 along = normalize(mix(fixed_axis,tangent,contour));
	return mat2(along,vec2(-along.y,along.x)/p.elongation);
}

vec3 gather_paint(vec2 uv, mat2 axes, vec2 radius, vec3 centre, float depth) {
	vec3 sum = centre;
	float weights = 1.0;
	for (int i=0;i<12;i++) {
		vec2 point = uv + (axes*TAPS[i])*radius;
		vec3 sample_color = pigment_at(point);
		vec3 delta = sample_color-centre;
		float color_error = dot(delta*delta,LUMA)/(p.tolerance*p.tolerance);
		float depth_error = abs(distance_at(point)-depth)/max(0.12,depth*0.035);
		float w = exp2(-2.0*color_error-depth_error*p.depth_guard*1.25);
		sum += sample_color*w;
		weights += w;
	}
	return mix(centre,sum/weights,p.fusion);
}

vec3 kuwahara(ivec2 px,vec3 centre,float depth,inout float form_value) {
	int r=int(floor(p.radius+0.5));
	ivec2 corners[4]=ivec2[](px,px+ivec2(r,0),px+ivec2(0,r),px+ivec2(r));
	float best=1e30;
	vec3 chosen=centre;
	float broad_value=0.0;
	float accepted=0.0;
	for(int i=0;i<4;i++) {
		vec2 range=texelFetch(quadrant_depth,corners[i],0).rg;
		float spread=max(depth-range.x,range.y-depth);
		float allowed=max(0.30,depth*0.075)/max(p.depth_guard*p.depth_guard,0.000001);
		if(p.depth_guard>0.0 && spread>allowed) continue;
		vec4 region=texelFetch(quadrants,corners[i],0);
		broad_value+=dot(region.rgb,LUMA);
		accepted+=1.0;
		if(region.a<best) { best=region.a; chosen=region.rgb; }
	}
	// Preserve the value of the broad plane without painting its fine noise back in.
	if(accepted>0.0) form_value=mix(form_value,broad_value/accepted,0.80);
	return mix(centre,chosen,p.fusion);
}

vec3 lay_pigment(vec3 color,float edge) {
	float value = max(0.0001,dot(color,LUMA));
	// Logarithmic bands keep very bright lamps finite at the coarsest setting.
	float tone = log2(1.0+value);
	float band = exp2(floor(tone*p.levels+0.5)/p.levels)-1.0;
	float staged = mix(value,band,p.poster);
	color *= staged/value;
	color = mix(vec3(staged),color,p.saturation);
	color *= exp2(vec3(0.32,0.02,-0.34)*p.warmth);
	return color*exp2(-min(edge,0.7)*p.outline*1.8);
}

vec3 surface_marks(vec3 color,vec2 screen_px,float scale) {
	vec2 tile_uv = screen_px/(p.tile_size*scale);
	float footprint = float(textureSize(brush_tile,0).x)/(p.tile_size*scale);
	float angle = radians(p.angle);
	mat2 turn = mat2(vec2(cos(angle),-sin(angle)),vec2(sin(angle),cos(angle)));
	vec4 ridge = textureLod(brush_tile,turn*tile_uv,max(0.0,log2(footprint)));
	float knife = dot(ridge.rg-0.5,vec2(-0.72,0.69));
	float thread = sin(6.28318*tile_uv.x*24.0)*sin(6.28318*tile_uv.y*18.0);
	thread *= 1.0-smoothstep(0.24,0.5,24.0/(p.tile_size*scale));
	float coverage = smoothstep(0.04,0.35,dot(color,LUMA));
	color *= exp2((knife*p.relief*1.85 + thread*p.weave*0.12)*coverage);
	return color*exp2(vec3(0.25,0.015,-0.23)*(ridge.a-0.5)*p.broken);
}

void main() {
	ivec2 px = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(destination);
	if (any(greaterThanEqual(px,size))) return;
	vec2 texel = 1.0/vec2(size);
	vec2 uv = (vec2(px)+0.5)*texel;
	float depth = distance_at(uv);
	float mask = p.strength*smoothstep(p.near_keep,p.near_keep+p.fade_span,depth);
	if (mask <= 0.00001 || uv.x < p.split) return;
	vec4 original = texelFetch(scene,px,0);
	vec3 source = sqrt(max(original.rgb,vec3(0.0)));
	float scale = float(size.y)/REFERENCE_HEIGHT;
	vec2 grad = local_gradient(uv,texel*max(1.0,scale*min(3.0,p.radius*0.4)));
	vec3 paint = source;
	float form_value=dot(source,LUMA);
	if (p.algorithm>0.5) paint = kuwahara(px,source,depth,form_value);
	else paint = gather_paint(uv,brush_axes(grad),texel*p.radius*scale,source,depth);
	paint = lay_pigment(paint,length(grad));
	paint = max(surface_marks(paint,vec2(px),scale),vec3(0.0));
	float painted_value=dot(paint,LUMA);
	paint *= mix(1.0,clamp(form_value/max(painted_value,0.0001),0.33,3.0),p.form_keep);
	mask *= 1.0-p.haze_keep*smoothstep(p.haze_reach*0.4,p.haze_reach,depth);
	mask *= 1.0-p.glare*smoothstep(0.75,2.2,dot(source,LUMA));
	imageStore(destination,px,vec4(mix(original.rgb,paint*paint,mask),original.a));
}
