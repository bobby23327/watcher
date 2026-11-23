shader_type spatial;
render_mode cull_disabled, depth_draw_always, diffuse_burley, specular_schlick_ggx;

#include "res://world/weather/horizon_light.gdshaderinc"

uniform sampler2D mirror_view : filter_linear;
uniform mat4 mirror_projection;
uniform float mirror_visibility = 0.0;
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform sampler2D terrain_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec4 swells[6];
uniform float wave_clock = 0.0;
uniform float wave_scale = 1.0;
// Horizontal orbital motion pinches the leading face as a swell approaches breaking.
uniform float orbital_steepness : hint_range(0.0,0.75) = 0.62;
uniform float shoreline_extent : hint_range(0.3,2.0) = 1.0;
uniform float whitecap_strength : hint_range(0.0,2.0) = 1.0;
uniform float squall : hint_range(0.0,1.0) = 0.0;
uniform float anomaly : hint_range(0.0,1.0) = 0.0;
varying vec3 water_position;
varying vec2 swell_gradient;
varying float crest_height;

vec2 sea_grid(vec2 uv) {
	vec2 radius = abs(uv);
	return uv * (85.0 + 190.0*radius*radius + 8000.0*pow(radius,vec2(8.0)));
}

float swell_phase(vec2 p,vec4 band,float index) {
	float bend = dot(p,band.yx*vec2(0.11,-0.12)) + index*1.7 + wave_clock*0.075;
	return dot(p,band.xy)-wave_clock*band.z + 0.76*sin(bend);
}

void vertex() {
	vec2 point = sea_grid(VERTEX.xz);
	vec2 slope = vec2(0.0);
	vec2 sweep = vec2(0.0);
	mat2 mapping = mat2(vec2(1.0,0.0), vec2(0.0,1.0));
	float height = 0.0;
	float radius = max(abs(VERTEX.x),abs(VERTEX.z));
	float grid_span = (85.0+570.0*radius*radius+72000.0*pow(radius,8.0))/135.5;
	for (int i = 0; i < 6; i++){
		float phase = swell_phase(point,swells[i],float(i));
		float resolved = 1.0-smoothstep(1.2,2.8,grid_span*length(swells[i].xy));
		float a = wave_scale * swells[i].w*resolved;
		vec2 dir = normalize(swells[i].xy);
		float orbit = orbital_steepness*a;
		sweep += orbit*dir*cos(phase);
		vec2 curvature = -orbit*dir*sin(phase);
		mapping[0] += curvature*swells[i].x;
		mapping[1] += curvature*swells[i].y;
		height += a * (sin(phase) - 0.14*cos(2.0*phase));
		slope += swells[i].xy * a * (cos(phase) + 0.28*sin(2.0*phase));
	}
	point += sweep;
	slope = inverse(transpose(mapping))*slope;
	water_position = vec3(point.x,height,point.y);
	VERTEX = water_position;
	swell_gradient = slope;
	crest_height = height / max(0.001,wave_scale);
	NORMAL = normalize(vec3(-slope.x,1.0,-slope.y));
}

vec2 ripple_field(vec2 p,float scale,vec2 drift) {
	vec2 uv = vec2(p.x*0.83+p.y*0.56,-p.x*0.56+p.y*0.83)*scale+drift;
	uv *= vec2(0.54,1.35);
	float h = texture(breakup,uv).r;
	float dx = texture(breakup,uv+vec2(0.004,0.0)).r-h;
	float dz = texture(breakup,uv+vec2(0.0,0.004)).r-h;
	return vec2(dx*0.45-dz*0.76,dx*0.30+dz*1.12);
}

vec2 capillary_slope(vec2 p,float distance_m) {
	vec2 drift = vec2(-0.009,0.014)*wave_clock;
	vec2 wind = ripple_field(p,0.076,drift);
	vec2 ripples = ripple_field(p.yx,0.229,-drift*1.8).yx;
	float fine = 1.0-smoothstep(18.0,95.0,distance_m);
	float medium = 1.0-smoothstep(56.0,380.0,distance_m);
	return medium*wind*5.4 + fine*ripples*3.1;
}

float shoal_distance(vec2 p) {
	float angle = atan(p.y,p.x);
	float coast = 1.0 + 0.035*sin(5.0*angle + 1.0) + 0.052*sin(3.0*angle);
	float cleft = (1.0-smoothstep(-28.0,-17.0,p.x))*exp(-pow((p.y-2.0)/4.2,2.0));
	return (length(p/vec2(32.5,22.5)) - coast) * 26.0 + 5.5*cleft;
}

float water_thickness(vec2 uv,mat4 inverse_projection,vec3 surface_view) {
	float depth = texture(terrain_depth,uv).r;
	#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
		vec3 ndc = vec3(uv,depth)*2.0-1.0;
	#else
		vec3 ndc = vec3(uv*2.0-1.0,depth);
	#endif
	vec4 back = inverse_projection*vec4(ndc,1.0);
	return max(0.0,surface_view.z-back.z/back.w);
}

float windward_breaker(vec2 p,float noise_field,float filaments) {
	vec2 wind = normalize(swells[0].xy);
	vec2 axes = vec2(dot(p,wind),dot(p,vec2(-wind.y,wind.x)));
	float lanes = texture(breakup,axes*vec2(0.019,0.007)+vec2(-wave_clock*0.003,0.0)).r;
	float torn = texture(breakup,axes*vec2(0.093,0.020)+vec2(-wave_clock*0.014,0.0)).r;
	float leading = swell_phase(p,swells[0],0.0);
	float crossing = swell_phase(p,swells[1],1.0);
	float fold = sin(leading+0.36*sin(crossing)+0.72*noise_field);
	float line = smoothstep(0.78,0.99,fold);
	float patch = smoothstep(0.54-0.09*squall,0.72-0.04*squall,lanes+0.09*sin(crossing));
	float fringe = smoothstep(0.31,0.64,torn)*(0.36+0.64*filaments);
	return line*patch*fringe*whitecap_strength*(0.58+0.4*squall);
}

float breakwater_wash(vec2 p,float noise_field,float filaments) {
	vec2 passage = vec2(38.0,-15.5);
	vec2 inlet = p-vec2(-112.0,-93.0);
	float pier = clamp(round(dot(inlet,passage)/dot(passage,passage)),0.0,8.0);
	vec2 delta = inlet-pier*passage;
	float yaw = 0.29+sin(pier*4.2)*0.24;
	vec2 local = vec2(cos(yaw)*delta.x-sin(yaw)*delta.y,sin(yaw)*delta.x+cos(yaw)*delta.y);
	float distance_m = (length(local/vec2(5.5,4.4))-1.0)*4.7;
	float collar = 1.0-smoothstep(0.0,2.8,abs(distance_m-0.9-noise_field));
	float lap = 0.5+0.5*sin(distance_m*2.1-wave_clock*1.3+5.6*noise_field);
	return collar*(0.16+0.45*filaments)*lap;
}

float broken_foam(vec2 p,float coast,float depth){
	vec2 flow = vec2(0.57,-0.23)*wave_clock;
	float broken = texture(breakup,(p-flow)*0.041).r;
	float lace = texture(breakup,p*0.13+flow*0.054).r;
	float retreat = texture(breakup,(p+flow*0.42)*0.088+vec2(lace*0.12)).r;
	float channels = abs(lace*0.68+retreat*0.32-0.49);
	float filaments = 1.0-smoothstep(0.016,0.095,channels);
	float shore = 1.0-smoothstep(0.7,(7.8+5.0*squall)*shoreline_extent,abs(coast-0.7));
	float phase = coast*1.05-wave_clock*1.26+broken*6.0;
	float front = smoothstep(0.32,0.93,sin(phase))*smoothstep(0.23,0.56,broken);
	float spent = (0.25+0.75*filaments)*smoothstep(-0.65,0.65,cos(phase))*(0.40+0.42*retreat);
	float contact_band = 1.0-smoothstep(0.015,0.095+0.055*broken,depth);
	float contact = contact_band*(0.15+0.46*filaments)*smoothstep(0.32,0.66,retreat);
	float offshore = windward_breaker(p,broken,filaments);
	float foam = max(max(shore*(front*(0.38+0.62*filaments) + spent*0.55),contact),offshore);
	return clamp(max(foam,breakwater_wash(p,broken,filaments)),0.0,1.0)*(1.0-anomaly);
}

vec3 water_color(vec2 p,float coast,float foam){
	float shelf = 1.0-smoothstep(-4.0,17.0,coast);
	vec3 deep = mix(vec3(0.002,0.016,0.023),vec3(0.0015,0.006,0.010),squall);
	vec3 tidal = mix(deep,vec3(0.011,0.062,0.069),shelf*0.55);
	float interference = 0.5+0.5*sin(length(p*0.065)+texture(breakup,p*0.018).r*4.0);
	vec3 oil = mix(vec3(0.006,0.014,0.022),vec3(0.032,0.016,0.055),interference);
	float crest = smoothstep(0.23,1.10,crest_height)*smoothstep(-0.031,0.19,dot(swell_gradient,vec2(-0.91,0.41)));
	tidal += crest*vec3(0.004,0.030,0.031);
	return mix(mix(tidal,oil,anomaly),vec3(0.47,0.57,0.55),foam*0.91);
}

vec3 sunset_glints(vec3 view_direction,vec3 normal,float wind) {
	vec3 reflected = reflect(-view_direction,normal);
	vec3 sunset = normalize(vec3(-0.40,0.12,-0.89));
	float streak = pow(max(0.0,dot(reflected,sunset)),17.0);
	float fresnel = pow(1.0-max(0.0,dot(view_direction,normal)),2.2);
	return vec3(0.41,0.174,0.079)*streak*fresnel*(0.8-wind*0.64)*(1.0-squall)*(1.0-anomaly);
}

void apply_planar_mirror(vec3 surface_position,inout vec3 radiance,inout vec3 color,inout float specular,inout float metallic) {
	if (mirror_visibility > 0.001) {
		vec4 projected = mirror_projection * vec4(surface_position,1.0);
		vec2 mirror_uv = projected.xy/projected.w*vec2(0.5,-0.5)+vec2(0.5);
		float edge = min(min(mirror_uv.x,1.0-mirror_uv.x),min(mirror_uv.y,1.0-mirror_uv.y));
		float reflected = step(-0.0001,edge)*mirror_visibility;
		radiance = texture(mirror_view,clamp(mirror_uv,vec2(0.0),vec2(1.0))).rgb*reflected*vec3(0.080,0.106,0.132);
		color *= 1.0-0.93*reflected;
		specular *= 1.0-0.94*reflected;
		metallic *= 1.0-reflected;
	}
}

void fragment(){
	vec2 p = water_position.xz;
	float view_range = length(CAMERA_POSITION_WORLD - water_position);
	float depth = water_thickness(SCREEN_UV,INV_PROJECTION_MATRIX,VERTEX);
	float coast = shoal_distance(p);
	float foam = broken_foam(p,coast,depth);
	vec2 slope = swell_gradient + capillary_slope(p,view_range)*wave_scale;
	vec3 world_normal = normalize(vec3(-slope.x,1.0,-slope.y));
	NORMAL = normalize((VIEW_MATRIX*vec4(world_normal,0.0)).xyz);
	ALBEDO = water_color(p,coast,foam);
	float catspaw = texture(breakup,(p+vec2(-wave_clock*0.4,0))*vec2(0.009,0.015)).r;
	ROUGHNESS = mix(mix(0.17+catspaw*0.27+0.035*squall,0.065,anomaly),0.68,foam);
	RADIANCE = vec4(vec3(0.004,0.012,0.018),mix(0.38,0.85,catspaw));
	EMISSION = sunset_glints(normalize(CAMERA_POSITION_WORLD-water_position),world_normal,catspaw)*(1.0-foam);
	METALLIC = mix(0.025+anomaly*0.16,0.0,foam);
	SPECULAR = 0.44;
	apply_planar_mirror(water_position,EMISSION,ALBEDO,SPECULAR,METALLIC);
	float transmission = exp(-depth*(1.8+0.72*squall))*0.36*(1.0-foam);
	ALPHA = 1.0-transmission;
	vec3 sightline = normalize(water_position-CAMERA_POSITION_WORLD);
	float sea_mist = 1.0-exp(-max(view_range-115.0,0.0)*mix(0.0027,0.0060,squall));
	FOG = vec4(horizon_light(sightline,squall,anomaly),sea_mist*0.97);
}
