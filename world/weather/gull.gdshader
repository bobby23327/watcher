shader_type spatial;
render_mode cull_disabled;

uniform float departure : hint_range(0.0,1.0) = 0.0;

void vertex(){
	float local_span = abs(VERTEX.x);
	float flap = sin(TIME * (2.4 + INSTANCE_CUSTOM.y) + INSTANCE_CUSTOM.x * 53.0);
	float gliding = smoothstep(0.05,0.69,sin(TIME*0.38+INSTANCE_CUSTOM.x*19.0));
	VERTEX.y += local_span * flap * (0.10 + gliding * 0.22);
}

void fragment(){
	ALBEDO = COLOR.rgb;
	ROUGHNESS = 0.91;
}
