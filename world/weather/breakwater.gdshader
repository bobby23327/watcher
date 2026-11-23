shader_type spatial;
render_mode cull_disabled;

uniform sampler2D erosion : repeat_enable, filter_linear_mipmap;
varying vec3 rock;

void vertex(){ rock = (MODEL_MATRIX*vec4(VERTEX,1.0)).xyz; }

void fragment(){
	float runs = texture(erosion,vec2((rock.x+rock.z)*0.05,rock.y*0.007)).r;
	float aggregate = texture(erosion,vec2(rock.z+rock.x,rock.y)*0.15).r;
	float wet = 1.0-smoothstep(0.8,4.3+2.0*runs,rock.y);
	vec3 concrete = mix(vec3(0.12,0.141,0.143),vec3(0.26,0.257,0.224),aggregate);
	concrete *= mix(0.55,1.0,smoothstep(0.28,0.57,runs));
	ALBEDO = mix(concrete,vec3(0.031,0.052,0.052),wet);
	ROUGHNESS = mix(0.86,0.36,wet);
}
