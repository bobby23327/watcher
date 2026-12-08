shader_type spatial;
render_mode skip_vertex_transform, blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 spray_sky_fill = vec3(0.45, 0.56, 0.62);
uniform vec3 spray_sun_color = vec3(0.95, 0.92, 0.86);
uniform vec3 spray_sun_dir = vec3(0.3, 0.7, 0.5);
uniform float spray_time = 0.0;

// INSTANCE_CUSTOM: x = alpha, y = life [0..1], z = seed [0..1], w = mode (0 = breaking crest plume, 1 = whipped spindrift flecks)
varying vec4 v_custom;
varying vec3 v_world_pos;
varying float v_view_z;

const mat2 SPRAY_ROT = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));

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

// Rotated multi-octave FBM prevents axis-aligned rectangular noise cells on close-up plumes.
float spray_fbm(vec2 p) {
	vec2 p1 = SPRAY_ROT * p;
	vec2 p2 = SPRAY_ROT * (p1 * 2.13 + vec2(3.1, -2.4));
	vec2 p3 = SPRAY_ROT * (p2 * 2.07 + vec2(-1.7, 4.3));
	return 0.52 * value_noise(p1) + 0.31 * value_noise(p2) + 0.17 * value_noise(p3);
}

void vertex() {
	v_custom = INSTANCE_CUSTOM;
	vec3 origin = MODEL_MATRIX[3].xyz;
	// Basis columns: X = ridge axis * width, Y = vertical scale (height), Z = wave forward/wind lean dir.
	vec3 x_vec = MODEL_MATRIX[0].xyz;
	float width = length(x_vec);
	vec3 right_axis = width > 1e-4 ? x_vec / width : vec3(1.0, 0.0, 0.0);
	float height = length(MODEL_MATRIX[1].xyz);
	vec3 forward_lean = MODEL_MATRIX[2].xyz;

	// True camera-facing billboard stabilized upward so quads never collapse edge-on or skew into slanted rectangles.
	vec3 to_cam = normalize(CAMERA_POSITION_WORLD - origin);
	vec3 cam_right = cross(vec3(0.0, 1.0, 0.0), to_cam);
	float cr_len = length(cam_right);
	cam_right = cr_len > 1e-3 ? cam_right / cr_len : right_axis;
	if (dot(cam_right, right_axis) < 0.0) cam_right = -cam_right;
	vec3 horiz_axis = normalize(mix(cam_right, right_axis, 0.22));

	vec3 cam_up = normalize(cross(horiz_axis, to_cam));
	if (cam_up.y < 0.0) cam_up = -cam_up;
	vec3 up_axis = normalize(mix(vec3(0.0, 1.0, 0.0), cam_up, 0.42));

	float top_w = clamp(VERTEX.y + 0.5, 0.0, 1.0);
	vec3 world = origin + horiz_axis * (VERTEX.x * width)
			+ up_axis * ((VERTEX.y + 0.36) * height)
			+ forward_lean * (top_w * top_w * height * 0.30);
	v_world_pos = world;
	vec3 view_pos = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	v_view_z = -view_pos.z;
	VERTEX = view_pos;
}

void fragment() {
	vec2 uv = UV;
	float v = 1.0 - uv.y;
	float u = uv.x * 2.0 - 1.0;

	// Strict tight inscribed-circle guard with quartic falloff makes rectangular quad silhouettes impossible.
	float radial = length(vec2(u, v * 2.0 - 1.0));
	if (radial >= 0.84) discard;
	float border = smoothstep(0.84, 0.24, radial);
	border *= border;

	float life = v_custom.y;
	float seed = v_custom.z;
	bool is_flecks = v_custom.w > 0.5;
	float dir_sign = seed > 0.5 ? 1.0 : -1.0;
	float flow_t = spray_time * 1.25 + seed * 13.7;

	float curl_u = u - (0.28 * v * v + 0.14 * life * v) * dir_sign;
	float arch_w = mix(0.62, 0.26, v) * mix(0.80, 1.12, sin(life * 3.1415926));
	vec2 sheet_p = vec2(curl_u / max(arch_w, 0.16), (v - 0.34) / 0.36);
	float sheet_r = length(sheet_p);

	float n = spray_fbm(vec2(curl_u * 4.4 - dir_sign * flow_t * 0.72, v * 4.6 - life * 2.15) + seed * 7.7);
	float fine_n = spray_fbm(vec2(curl_u * 9.8 - dir_sign * flow_t * 1.15, v * 10.2 - life * 3.1) + seed * 15.3);
	float root_fade = smoothstep(0.06, 0.28, v) * smoothstep(0.88, 0.30, v);
	float plume = smoothstep(0.76, 0.18, sheet_r + (0.58 - n) * 0.62) * root_fade * border;
	float lacy_plume = plume * smoothstep(0.36, 0.80, n * 0.52 + fine_n * 0.48);

	// 14 crisp ballistic water droplets & frothy spray flecks whipping off the breaking wave top.
	float drops = 0.0;
	for (int d = 0; d < 14; d++) {
		float fd = float(d);
		float h0 = hash21(vec2(seed * 47.0 + fd * 7.9, fd * 13.7 + 1.3));
		float h1 = hash21(vec2(seed * 31.0 + fd * 11.3, fd * 6.1 + 2.9));
		float du = mix(-0.46, 0.46, h0) + dir_sign * (0.16 + 0.24 * h1) * life;
		float dv = 0.18 + (0.48 + 0.22 * h1) * sin(clamp(life * 1.16 + h0 * 0.15, 0.0, 1.0) * 3.1415926);
		vec2 diff = vec2(u - du, v - dv);
		vec2 vel = normalize(vec2(dir_sign * 0.76, 0.58 - 0.86 * life));
		float along = dot(diff, vel);
		float across = dot(diff, vec2(-vel.y, vel.x));
		float r_drop = length(vec2(along * 0.48, across * 1.45));
		float size = mix(0.016, 0.036, h1) * (is_flecks ? 0.88 : 1.02) * (1.0 - 0.26 * life);
		drops = max(drops, smoothstep(size, size * 0.20, r_drop));
	}
	drops *= border * smoothstep(0.03, 0.14, life) * (1.0 - smoothstep(0.76, 0.98, life));

	float plume_gain = is_flecks ? 0.36 : 0.62;
	float shape = max(lacy_plume * plume_gain, drops * 0.96);
	if (shape <= 0.04) discard;

	float raw_depth = textureLod(depth_texture, SCREEN_UV, 0.0).r;
	float depth_fade = 1.0;
	if (raw_depth > 0.0) {
		vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, raw_depth, 1.0);
		vec4 view_scene = INV_PROJECTION_MATRIX * ndc;
		float scene_z = -view_scene.z / max(abs(view_scene.w), 1e-5);
		depth_fade = smoothstep(0.0, 2.2, scene_z - v_view_z);
	}

	float dist = length(v_world_pos - CAMERA_POSITION_WORLD);
	float near_fade = smoothstep(5.5, 14.5, dist);
	float far_fade = 1.0 - smoothstep(380.0, 560.0, dist);
	float alpha = v_custom.x * shape * depth_fade * near_fade * far_fade;
	if (alpha <= 0.022) discard;

	vec3 view_dir = normalize(v_world_pos - CAMERA_POSITION_WORLD);
	float forward_scatter = pow(max(0.0, dot(view_dir, -spray_sun_dir)), 3.0) * 0.44;
	vec3 root_tint = vec3(0.68, 0.79, 0.83);
	vec3 tip_tint = vec3(0.96, 0.98, 1.00);
	vec3 pigment = mix(root_tint, tip_tint, clamp(v * 0.68 + drops * 0.72 + fine_n * 0.20, 0.0, 1.0));
	vec3 lit = pigment * (spray_sky_fill * (1.32 + 0.32 * v) + spray_sun_color * (0.32 + forward_scatter));
	ALBEDO = lit;
	ALPHA = clamp(alpha, 0.0, is_flecks ? 0.66 : 0.74);
}
