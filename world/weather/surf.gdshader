shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;

uniform vec4 swells[6];
uniform float wave_clock;
uniform float wave_scale = 1.0;
uniform float squall;
uniform float anomaly;
varying float mist_opacity;

void vertex() {
	vec3 rock = MODEL_MATRIX[3].xyz;
	vec2 outwards = normalize(rock.xz);
	float clock = wave_clock*(0.22+0.07*INSTANCE_CUSTOM.y) + INSTANCE_CUSTOM.x*7.0;
	float age = fract(clock - INSTANCE_CUSTOM.z*0.22);
	float burst = floor(clock - INSTANCE_CUSTOM.z*0.22);
	float seed = fract(sin(burst*32.64+INSTANCE_CUSTOM.w*651.0)*314.2);
	float heave = 0.0;
	for(int i=0;i<6;i++){
		float bend = dot(rock.xz,swells[i].yx*vec2(0.11,-0.12))+float(i)*1.7+wave_clock*0.075;
		float phase = dot(rock.xz,swells[i].xy)-wave_clock*swells[i].z+0.76*sin(bend);
		heave += swells[i].w*(sin(phase)-0.14*cos(2.0*phase));
	}
	float strike = max(0.0,0.45+0.6*heave);
	float flight = sin(age*3.14159)*(2.5+5.2*squall)*(0.35+0.75*seed);
	rock.y = heave*wave_scale + 0.28 + flight;
	rock.xz += outwards*(0.55+2.7*age)*(0.25+seed) + vec2(0.9,0.22)*age*age*(1.0+squall);
	mist_opacity = (1.0-anomaly)*strike*(1.0-age)*smoothstep(0.0,0.09,age);
	vec4 point = VIEW_MATRIX*vec4(rock,1.0);
	point.xy += VERTEX.xy*(0.08+0.32*age+0.21*seed)*(1.0+0.6*squall);
	POSITION = PROJECTION_MATRIX*point;
}

void fragment() {
	float edge = max(0.0,1.0-dot(UV*2.0-1.0,UV*2.0-1.0));
	ALBEDO = vec3(0.49,0.62,0.68);
	ALPHA = edge*edge*mist_opacity*0.46;
}
