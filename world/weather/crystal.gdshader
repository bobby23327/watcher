shader_type spatial;
render_mode cull_disabled, depth_draw_always;
#include "res://world/weather/environment_time.gdshaderinc"

uniform sampler2D veins : repeat_enable, filter_linear_mipmap;
uniform float emergence : hint_range(0.0,1.0);
varying vec3 ice_position;
varying float crest_ice;

void vertex(){
	crest_ice = COLOR.r;
	VERTEX.y -= (1.0-emergence)*148.0;
	ice_position = VERTEX;
}

vec3 glacial_strata(vec2 sheet,float crest,float height) {
	float ribbons = texture(veins,sheet*vec2(0.52,0.24)).r;
	float capillaries = texture(veins,sheet*vec2(2.1,0.68)+ribbons*0.17).r;
	float seam = abs(ribbons+0.12*capillaries-0.565);
	float veins_mask = 1.0-smoothstep(0.004,0.025,seam);
	float filaments = smoothstep(0.56,0.75,capillaries);
	float shelf = texture(veins,vec2(sheet.x*0.23,sheet.y*3.9)+ribbons*0.11).r;
	vec3 depth = mix(vec3(0.007,0.018,0.030),vec3(0.011,0.043,0.055),ribbons);
	float light = veins_mask*(0.3+0.7*filaments)*smoothstep(8.0,45.0,height);
	return depth + vec3(0.024,0.075,0.086)*(light+crest*(0.10+0.31*shelf))+vec3(0.004,0.014,0.017)*smoothstep(0.52,0.73,shelf);
}

void fragment(){
	float arc = atan(ice_position.x,-ice_position.z)*535.0;
	vec2 sheet = vec2(arc*0.019+ice_position.y*0.007,ice_position.y*0.011);
	float folds = texture(veins,sheet+vec2(0.0,ENVIRONMENT_TIME*0.00023)).r;
	float frosting = crest_ice*smoothstep(0.33,0.73,folds);
	ALBEDO = mix(vec3(0.008,0.026,0.038),vec3(0.058,0.115,0.133),frosting);
	EMISSION = glacial_strata(sheet,crest_ice,ice_position.y);
	ROUGHNESS = 0.44+0.20*frosting;
	METALLIC = 0.045;
	SPECULAR = 0.30;
	RADIANCE = vec4(vec3(0.015,0.033,0.048),0.73);
	float mist_top = 29.0+9.0*folds;
	float sea_mist = 1.0-smoothstep(-1.0,mist_top,ice_position.y);
	// The pale base belongs to the ice. A custom FOG output would erase intervening lighthouse shafts.
	ALBEDO = mix(ALBEDO,vec3(0.145,0.175,0.202),sea_mist*0.91);
	ALPHA = smoothstep(-6.0,10.0+6.0*folds,ice_position.y);
}
