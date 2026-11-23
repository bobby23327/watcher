shader_type spatial;
render_mode shadows_disabled;
uniform bool sheltered = false;
uniform float anomaly = 0.0;
varying vec3 drop_position;

void vertex(){
	drop_position = MODEL_MATRIX[3].xyz;
}

void fragment(){
	if (sheltered && length(drop_position.xz) < 4.0 && drop_position.y < 40.5){
		discard;
	}
	ALBEDO = vec3(0.14,0.22,0.27);
	ROUGHNESS = 0.09;
	METALLIC = 0.39;
	SPECULAR = 0.90;
	EMISSION = vec3(0.12,0.15,0.20)*pow(1.0-max(0.0,dot(NORMAL,VIEW)),2.0);
	ALPHA = 0.81*anomaly;
}
