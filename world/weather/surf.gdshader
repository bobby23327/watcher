shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;

uniform sampler2D spray_noise : repeat_enable, filter_linear_mipmap;
uniform vec4 swells[6];
uniform float wave_clock;
uniform float wave_scale = 1.0;
uniform float squall;
uniform float anomaly;
varying float mist_opacity;
varying float age;
varying float seed;

float incoming_swell(vec2 rock) {
	float heave = 0.0;
	for(int i=0;i<6;i++){
		float bend = dot(rock,swells[i].yx*vec2(0.11,-0.12))+float(i)*1.7+wave_clock*0.075;
		float phase = dot(rock,swells[i].xy)-wave_clock*swells[i].z+0.76*sin(bend);
		heave += swells[i].w*(sin(phase)-0.14*cos(2.0*phase));
	}
	return heave;
}

void vertex() {
	vec3 rock = MODEL_MATRIX[3].xyz;
	float clock = wave_clock*(0.24+0.077*INSTANCE_CUSTOM.y)+INSTANCE_CUSTOM.x*8.7-INSTANCE_CUSTOM.z*0.19;
	age = fract(clock);
	seed = fract(sin(floor(clock)*32.64+INSTANCE_CUSTOM.w*651.0)*314.2);
	float heave = incoming_swell(rock.xz);
	float strike = smoothstep(-0.48,0.95,heave);
	float lift = pow(sin(age*3.14159),0.81);
	float splash = (0.68+seed*2.15)*(0.65+1.45*squall)*(0.32+strike)*lift;
	float elevation = VERTEX.y+0.5;
	rock.y = heave*wave_scale-0.13 + splash*elevation;
	rock.xz += normalize(rock.xz)*elevation*(0.25+seed)*lift;
	rock.xz += vec2(1.0,0.25)*elevation*age*(0.33+squall);
	vec4 point = VIEW_MATRIX*vec4(rock,1.0);
	float breadth = (0.56+1.15*seed)*(0.70+0.83*squall)*lift;
	point.x += VERTEX.x*breadth*(0.52+1.55*elevation);
	mist_opacity = (1.0-anomaly)*strike*(1.0-age)*smoothstep(0.0,0.09,age);
	POSITION = PROJECTION_MATRIX*point;
}

void fragment() {
	vec2 spray = vec2(UV.x-0.5,1.0-UV.y);
	vec2 offset = vec2(seed*4.19,seed*1.23+age*0.15);
	float wind = texture(spray_noise,UV*vec2(0.52,0.67)+offset).r;
	float threads = texture(spray_noise,UV*vec2(1.8,0.41)+offset*1.61).r;
	float crown = clamp(0.28+0.72*wind+0.25*(threads-0.48),0.0,0.98);
	float edge = abs(spray.x+(wind-0.5)*0.37)/(0.19+0.22*spray.y);
	float fan = (1.0-smoothstep(0.54,1.24,edge))*(1.0-smoothstep(crown-0.26,crown,spray.y));
	float strands = smoothstep(0.38,0.65,threads+0.13*(wind-0.5));
	float haze = 0.19+0.81*strands;
	ALBEDO = mix(vec3(0.26,0.37,0.42),vec3(0.58,0.66,0.69),wind);
	ALPHA = fan*haze*mist_opacity*0.48;
}
