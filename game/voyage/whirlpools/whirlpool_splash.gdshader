shader_type spatial;
render_mode skip_vertex_transform, blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 splash_sky_fill = vec3(0.45, 0.56, 0.62);
uniform vec3 splash_sun_color = vec3(0.95, 0.92, 0.86);
uniform vec3 splash_sun_dir = vec3(0.3, 0.7, 0.5);
uniform float splash_time = 0.0;

varying vec4 v_custom; // x = alpha, y = life [0..1], z = seed, w = spin_sign
varying vec3 v_world_pos;
varying float v_view_z;

float hash21(vec2 p) {
	p = fract(p * vec2(234.34, 435.345));
	p += dot(p, p + 34.23);
	return fract(p.x * p.y);
}

float value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash21(i);
	float b = hash21(i + vec2(1.0, 0.0));
	float c = hash21(i + vec2(0.0, 1.0));
	float d = hash21(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float splash_fbm(vec2 p) {
	return 0.62 * value_noise(p) + 0.38 * value_noise(p * 2.27 + vec2(2.1, -1.7));
}

void vertex() {
	v_custom = INSTANCE_CUSTOM;
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec3 swirl_vec = MODEL_MATRIX[0].xyz;
	float width = length(swirl_vec);
	vec3 tang = width > 1e-4 ? swirl_vec / width : vec3(1.0, 0.0, 0.0);
	float height = length(MODEL_MATRIX[1].xyz);
	vec3 radial_out = MODEL_MATRIX[2].xyz;

	// Velocity-aligned hybrid billboard: upright curling splash from helm view, whipping spray fan from overhead.
	vec3 to_cam = normalize(CAMERA_POSITION_WORLD - origin);
	vec3 cross_axis = cross(to_cam, tang);
	float cross_len = length(cross_axis);
	vec3 up_axis = cross_len > 1e-3 ? cross_axis / cross_len : vec3(0.0, 1.0, 0.0);
	vec3 preferred_up = normalize(vec3(0.0, 1.0, 0.0) + radial_out * 0.35);
	if (dot(up_axis, preferred_up) < 0.0) up_axis = -up_axis;

	vec3 world = origin + tang * (VERTEX.x * width) + up_axis * ((VERTEX.y + 0.22) * height);
	v_world_pos = world;
	vec3 view_pos = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	v_view_z = -view_pos.z;
	VERTEX = view_pos;
}

void fragment() {
	vec2 uv = UV;
	// Quad UV.y = 0 at top in Godot QuadMesh, flip so v = 0 is foamy root and v = 1 is leaping tip.
	float v = 1.0 - uv.y;
	float u = uv.x * 2.0 - 1.0;
	if (abs(u) > 0.96 || v < 0.02 || v > 0.98) discard;

	float life = v_custom.y;
	float seed = v_custom.z;
	float spin = v_custom.w;

	// Sweeping windswept spray fan curving forward in the swirl direction.
	float curl_u = u - (0.42 * v * v + 0.18 * life * v) * spin;
	float arch_width = mix(0.76, 0.36, v) * mix(0.75, 1.15, sin(life * 3.1415926));
	vec2 sheet_p = vec2(curl_u / max(arch_width, 0.15), (v - 0.34) / 0.42);
	float sheet_r = length(sheet_p);

	float flow_t = splash_time * 0.95 + seed * 11.3;
	float n = splash_fbm(vec2(curl_u * 3.1 - spin * flow_t * 0.62, v * 3.4 - life * 1.55) + seed * 7.1);
	float fine_n = value_noise(vec2(curl_u * 7.2 - spin * flow_t * 0.9, v * 7.0 - life * 2.3) + seed * 13.7);

	// Strict inscribed-circle guard eliminates any rectangular quad silhouette from every viewing angle.
	float radial = length(vec2(u, v * 2.0 - 1.0));
	if (radial >= 0.94) discard;
	float border = smoothstep(0.94, 0.46, radial);
	float root_fade = smoothstep(0.06, 0.32, v) * smoothstep(0.94, 0.38, v);
	float plume = smoothstep(0.86, 0.22, sheet_r + (0.54 - n) * 0.56) * root_fade * border;
	float lacy_plume = plume * smoothstep(0.28, 0.80, n * 0.64 + fine_n * 0.36);

	// 8 crisp ballistic water droplets & spray flecks whipping off the curling crest.
	float drops = 0.0;
	for (int d = 0; d < 8; d++) {
		float fd = float(d);
		float h0 = hash21(vec2(seed * 41.0 + fd * 7.3, fd * 13.1 + 1.7));
		float h1 = hash21(vec2(seed * 29.0 + fd * 11.9, fd * 5.7 + 3.1));
		float du = mix(-0.46, 0.46, h0) + spin * (0.28 + 0.28 * h1) * life;
		float dv = 0.24 + (0.44 + 0.22 * h1) * sin(clamp(life * 1.15 + h0 * 0.18, 0.0, 1.0) * 3.1415926);
		vec2 diff = vec2(u - du, v - dv);
		vec2 dir = normalize(vec2(spin * 0.88, 0.48 - 0.78 * life));
		float along = dot(diff, dir);
		float across = dot(diff, vec2(-dir.y, dir.x));
		float r_drop = length(vec2(along * 0.44, across * 1.45));
		float size = mix(0.024, 0.048, h1) * (1.0 - 0.35 * life);
		drops = max(drops, smoothstep(size, size * 0.20, r_drop));
	}
	drops *= border * smoothstep(0.04, 0.20, life) * (1.0 - smoothstep(0.72, 0.98, life));

	float shape = max(lacy_plume * 0.72, drops * 0.95);
	if (shape <= 0.008) discard;

	float raw_depth = textureLod(depth_texture, SCREEN_UV, 0.0).r;
	float depth_fade = 1.0;
	if (raw_depth > 0.0) {
		vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, raw_depth, 1.0);
		vec4 view_scene = INV_PROJECTION_MATRIX * ndc;
		float scene_z = -view_scene.z / max(abs(view_scene.w), 1e-5);
		depth_fade = smoothstep(0.0, 2.8, scene_z - v_view_z);
	}

	float dist = length(v_world_pos - CAMERA_POSITION_WORLD);
	float near_fade = smoothstep(2.0, 7.0, dist);
	float far_fade = 1.0 - smoothstep(320.0, 455.0, dist);

	float alpha = v_custom.x * shape * depth_fade * near_fade * far_fade;
	if (alpha <= 0.006) discard;

	vec3 view_dir = normalize(v_world_pos - CAMERA_POSITION_WORLD);
	float forward_scatter = pow(max(0.0, dot(view_dir, -splash_sun_dir)), 3.0) * 0.45;
	// Cool aerated North Atlantic sea-foam shadow at the root brightening into crisp white sunlit droplets at the tip.
	vec3 root_tint = vec3(0.56, 0.70, 0.74);
	vec3 tip_tint = vec3(0.90, 0.95, 0.97);
	vec3 pigment = mix(root_tint, tip_tint, clamp(v * 0.85 + drops * 0.55 + fine_n * 0.22, 0.0, 1.0));
	vec3 lit = pigment * (splash_sky_fill * (1.15 + 0.35 * v) + splash_sun_color * (0.28 + forward_scatter));
	ALBEDO = lit;
	ALPHA = clamp(alpha, 0.0, 0.74);
}
