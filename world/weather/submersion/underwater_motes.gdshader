shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, skip_vertex_transform;

uniform vec3 box_size;
uniform vec4 eye_and_surface;
uniform vec4 time_sun_and_voyage_origin;
varying flat float brightness;

void vertex() {
	vec3 eye = eye_and_surface.xyz;
	vec3 seed = MODEL_MATRIX[3].xyz - eye;
	vec3 chart_eye = eye + vec3(time_sun_and_voyage_origin.z, 0.0, time_sun_and_voyage_origin.w);
	vec3 drift = mix(vec3(-0.027, -0.010, 0.012), vec3(0.032, 0.009, 0.034), INSTANCE_CUSTOM.rgb);
	vec3 half_extent = box_size * 0.5;
	vec3 relative = mod(seed - chart_eye + time_sun_and_voyage_origin.x * drift + half_extent, box_size) - half_extent;
	float range_m = length(relative);
	float depth = eye_and_surface.w - relative.y;
	float in_water = smoothstep(0.035, 0.24, depth);
	float near_fade = smoothstep(0.7, 1.3, range_m);
	float far_fade = 1.0 - smoothstep(3.5, 6.0, range_m);
	float fade = in_water * near_fade * far_fade;
	float width_m = mix(0.004, 0.015, INSTANCE_CUSTOM.r) * fade;
	VERTEX = (VIEW_MATRIX * vec4(eye + relative, 1.0)).xyz + vec3(VERTEX.xy * width_m, 0.0);
	brightness = fade * mix(0.46, 0.96, INSTANCE_CUSTOM.g) * (0.45 + 0.55 * time_sun_and_voyage_origin.y);
}

void fragment() {
	vec2 disk = 2.0 * UV - 1.0;
	if (dot(disk, disk) > 1.0) discard;
	ALBEDO = vec3(0.15, 0.31, 0.37) * brightness;
}
