shader_type spatial;
render_mode cull_disabled;

uniform sampler2D veins : repeat_enable, filter_linear_mipmap;
uniform float emergence : hint_range(0.0,1.0);
varying vec3 plane_point;

void vertex(){
	plane_point = VERTEX;
	VERTEX.y -= (1.0-emergence)*94.0;
}

void fragment(){
	vec2 sheet = vec2((plane_point.x+0.73*plane_point.z)*0.009,plane_point.y*0.0032);
	float cleavage = texture(veins,sheet+vec2(0.0,TIME*0.00032)).r;
	float fractures = 1.0-smoothstep(0.007,0.034,abs(cleavage-0.50));
	float strata = texture(veins,vec2(sheet.x*0.7+sheet.y*4.0,sheet.y*8.0)).r;
	float rim = pow(1.0-max(dot(NORMAL,VIEW),0.0),3.0);
	ALBEDO = mix(vec3(0.012,0.051,0.066),vec3(0.031,0.085,0.103),strata);
	EMISSION = vec3(0.013,0.046,0.052)*(fractures*0.33+rim*0.49);
	ROUGHNESS = 0.28;
	METALLIC = 0.39;
}
