shader_type spatial;
render_mode cull_disabled;
#include "res://world/weather/shore_impact/coast_wet_surface.gdshaderinc"

#include "res://world/ecology/coastal_rock.gdshaderinc"
varying vec3 coast_normal;
uniform sampler2D erosion : repeat_enable, filter_linear_mipmap;
varying vec3 rock;

void vertex() {
	vec4 world = MODEL_MATRIX * vec4(VERTEX, 1.0);
	rock = world.xyz;
	coast_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	wet_coast_point = (wet_coast_from_world * world).xyz;
}

void fragment(){
	float runs = texture(erosion,vec2((rock.x+rock.z)*0.05,rock.y*0.007)).r;
	float aggregate = texture(erosion,vec2(rock.z+rock.x,rock.y)*0.15).r;
	float wet = 1.0-smoothstep(0.8,4.3+2.0*runs,rock.y);
	vec3 concrete = mix(vec3(0.12,0.141,0.143),vec3(0.26,0.257,0.224),aggregate);
	concrete *= mix(0.55,1.0,smoothstep(0.28,0.57,runs));
	ALBEDO = mix(concrete,vec3(0.031,0.052,0.052),wet);
	ROUGHNESS = mix(0.86,0.36,wet);
	float joint = 1.0 - smoothstep(0.015, 0.09, abs(fract(wet_coast_point.y * 0.68) - 0.5));
	living_rock(wet_coast_point, normalize(coast_normal), joint, 0.0, true, ALBEDO, ROUGHNESS, NORMAL, mat3(VIEW_MATRIX));
	coat_with_seawater(seawater_film(wet_coast_point), ALBEDO, ROUGHNESS);
}
