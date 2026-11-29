shader_type spatial;
render_mode cull_disabled;

uniform vec3 well_min;
uniform vec3 well_max;
uniform mat4 well_from_surface;

varying vec3 well_position;

void vertex() {
	VERTEX = (well_from_surface * vec4(VERTEX, 1.0)).xyz;
	NORMAL = (well_from_surface * vec4(NORMAL, 0.0)).xyz;
	well_position = VERTEX;
}

void fragment() {
	if (any(lessThan(well_position, well_min)) || any(greaterThan(well_position, well_max))) {
		discard;
	}
	float ripples = 0.5 + 0.27 * sin(dot(UV, vec2(39.0, 52.0))) + 0.23 * sin(dot(UV, vec2(83.0, -26.0)));
	float grazing = pow(1.0 - clamp(abs(dot(NORMAL, VIEW)), 0.0, 1.0), 3.0);
	ALBEDO = mix(vec3(0.027, 0.082, 0.099), vec3(0.16, 0.25, 0.30), 0.25 * ripples + 0.55 * grazing);
	ROUGHNESS = 0.14 + 0.10 * ripples;
	SPECULAR = 0.62;
}
