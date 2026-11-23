shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;

uniform bool sheltered = false;
varying float softness;

void vertex() {
	vec4 point = MODELVIEW_MATRIX[3];
	vec3 rain_world = MODEL_MATRIX[3].xyz;
	vec3 angled_rain = mat3(VIEW_MATRIX)*normalize(vec3(0.72,-0.66,0.18));
	vec2 along = normalize(angled_rain.xy);
	vec2 across = vec2(along.y,-along.x);
	float distance_m = length(point.xyz);
	softness = smoothstep(4.5,10.0,distance_m)*(1.0-smoothstep(30.0,49.0,distance_m));
	if (sheltered && (distance_m < 7.5 || (length(rain_world.xz) < 4.0 && rain_world.y < 40.5))) {
		softness = 0.0;
	}
	point.xy += across*VERTEX.x*0.017+along*VERTEX.y*0.38;
	POSITION = PROJECTION_MATRIX*point;
}

void fragment() {
	float tapered = 1.0-abs(UV.x*2.0-1.0);
	ALBEDO = vec3(0.46,0.56,0.68);
	ALPHA = softness*tapered*sin(3.14159*UV.y)*0.25;
}
