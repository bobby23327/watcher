shader_type spatial;
render_mode cull_disabled, shadows_disabled, depth_draw_never, skip_vertex_transform;

uniform sampler2D droplet_noise : repeat_enable, filter_linear_mipmap;
varying vec2 noise_offset;
varying float opacity;
varying float seed;

void vertex() {
	seed = INSTANCE_CUSTOM.w;
	float age = INSTANCE_CUSTOM.z;
	float life = clamp(age / max(0.01, COLOR.g), 0.0, 1.0);
	float floc = smoothstep(0.88, 0.98, seed);
	float diameter_m = mix(0.046, 0.32 + 0.18 * floc, seed * seed) * (0.70 + 0.95 * life);
	vec3 center = MODELVIEW_MATRIX[3].xyz;
	vec2 travel = MODELVIEW_MATRIX[0].xy;
	vec2 axis = length(travel) > 0.005 ? normalize(travel) : vec2(1.0, 0.0);
	center.xy += mat2(axis, vec2(-axis.y, axis.x)) * (VERTEX.xy * diameter_m * vec2(1.55, 0.68));
	VERTEX = center;
	NORMAL = normalize((VIEW_MATRIX * vec4(0.12, 0.97, -0.17, 0.0)).xyz);
	POSITION = PROJECTION_MATRIX * vec4(center, 1.0);
	noise_offset = vec2(seed * 5.0, COLOR.r * 3.1 + 0.09 * age);
	opacity = COLOR.a * smoothstep(0.0, 0.08, life) * (1.0 - smoothstep(0.48, 1.0, life));
}

void fragment() {
	vec2 local = UV * 2.0 - 1.0;
	float density = texture(droplet_noise, UV * vec2(0.68, 0.57) + noise_offset).r;
	float radius = length(local) + 0.78 * (density - 0.5);
	float veil = 1.0 - smoothstep(0.18, 0.98, radius);
	float grains = texture(droplet_noise, UV * vec2(1.15, 2.45) + noise_offset.yx).r;
	float beads = smoothstep(0.32, 0.64, density * 0.34 + grains * 0.66);
	float floc = smoothstep(0.88, 0.98, seed);
	ALBEDO = mix(vec3(0.45, 0.52, 0.54), vec3(0.77, 0.81, 0.82), beads);
	ALBEDO = mix(ALBEDO, vec3(0.91, 0.94, 0.90), floc);
	ROUGHNESS = 0.89;
	SPECULAR = 0.16;
	ALPHA = veil * (0.25 + 0.75 * beads) * opacity * (mix(0.68, 0.34, seed) + floc * 0.44);
}
