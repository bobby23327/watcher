shader_type spatial;

uniform vec4 shale : source_color = vec4(0.44, 0.49, 0.51, 1.0);
uniform vec4 silver : source_color = vec4(0.68, 0.71, 0.70, 1.0);
uniform vec4 grass : source_color = vec4(0.36, 0.41, 0.32, 1.0);
varying vec3 position_m;
varying vec3 cliff_normal;

void vertex() {
	position_m = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	cliff_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

void fragment() {
	float bed = dot(position_m, vec3(0.31, 0.86, -0.23));
	float strata = 0.5 + 0.5 * sin(bed * 0.52 + 0.46 * sin(position_m.z * 0.15));
	float bedding = smoothstep(0.81, 0.95, strata);
	float uplift = clamp(0.35 + 0.28 * cliff_normal.x + position_m.y * 0.004, 0.08, 0.85);
	vec3 stone = mix(shale.rgb, silver.rgb, uplift + 0.065 * bedding);
	float turf = smoothstep(0.79, 0.96, cliff_normal.y) * smoothstep(2.0, 5.0, position_m.y);
	float wet = 1.0 - smoothstep(0.2, 2.25, position_m.y);
	ALBEDO = mix(stone, grass.rgb, turf * 0.65) * (1.0 - wet * 0.32);
	ROUGHNESS = mix(0.91, 0.52, wet);
}
