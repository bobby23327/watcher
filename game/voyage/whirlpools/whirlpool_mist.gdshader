shader_type spatial;
render_mode skip_vertex_transform, blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 mist_sky_fill = vec3(0.45, 0.56, 0.62);
uniform vec3 mist_sun_color = vec3(0.95, 0.92, 0.86);
uniform vec3 mist_sun_dir = vec3(0.3, 0.7, 0.5);
uniform float mist_time = 0.0;

varying vec4 v_custom;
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

float soft_fbm(vec2 p) {
	float v = 0.52 * value_noise(p);
	v += 0.30 * value_noise(p * 2.17 + vec2(1.7, -2.3));
	v += 0.18 * value_noise(p * 4.31 + vec2(-3.1, 1.9));
	return v;
}

void vertex() {
	v_custom = INSTANCE_CUSTOM;
	vec3 origin = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	vec3 to_cam = CAMERA_POSITION_WORLD - origin;
	to_cam.y = 0.0;
	vec3 forward = length(to_cam) > 1e-4 ? normalize(to_cam) : vec3(0.0, 0.0, 1.0);
	vec3 right = normalize(cross(vec3(0.0, 1.0, 0.0), forward));
	vec3 up = vec3(0.0, 1.0, 0.0);
	float scale_x = length(MODEL_MATRIX[0].xyz);
	float scale_y = length(MODEL_MATRIX[1].xyz);
	vec3 world = origin + right * (VERTEX.x * scale_x) + up * (VERTEX.y * scale_y);
	v_world_pos = world;
	vec3 view_pos = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	v_view_z = -view_pos.z;
	VERTEX = view_pos;
}

void fragment() {
	vec2 centered = UV * 2.0 - 1.0;
	float radial = length(centered);
	if (radial >= 0.94) discard;

	vec3 view_dir = normalize(v_world_pos - CAMERA_POSITION_WORLD);
	// Vertical spray curtains read dramatically from helm/horizon views and dissolve softly from high overhead views.
	float horizon_view = 1.0 - smoothstep(0.32, 0.72, abs(view_dir.y));
	if (horizon_view <= 0.005) discard;

	float seed = v_custom.y;
	float drift = mist_time * 0.32 + seed * 6.283185;
	float wisp = soft_fbm(UV * 3.1 + vec2(drift * 0.42, -drift * 0.28));
	// Strict inscribed-circle guard guarantees zero rectangular billboard edges against bright clouds.
	float edge_guard = smoothstep(0.95, 0.48, radial);
	float wisp_edge = smoothstep(0.86, 0.20, radial + (0.5 - wisp) * 0.30) * edge_guard;
	float soft_disc = wisp_edge * wisp_edge;
	float vertical_shape = smoothstep(0.06, 0.36, UV.y) * smoothstep(0.92, 0.28, UV.y);

	float raw_depth = textureLod(depth_texture, SCREEN_UV, 0.0).r;
	float depth_fade = 1.0;
	if (raw_depth > 0.0) {
		vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, raw_depth, 1.0);
		vec4 view_scene = INV_PROJECTION_MATRIX * ndc;
		float scene_z = -view_scene.z / max(abs(view_scene.w), 1e-5);
		depth_fade = smoothstep(0.0, 4.0, scene_z - v_view_z);
	}

	float dist = length(v_world_pos - CAMERA_POSITION_WORLD);
	float near_fade = smoothstep(3.0, 12.0, dist);
	float far_fade = 1.0 - smoothstep(620.0, 900.0, dist);

	float alpha = v_custom.x * horizon_view * soft_disc * vertical_shape * smoothstep(0.30, 0.84, wisp) * depth_fade * near_fade * far_fade;
	if (alpha <= 0.004) discard;

	float forward_scatter = pow(max(0.0, dot(view_dir, -mist_sun_dir)), 3.0) * 0.40;
	vec3 spray_tint = vec3(0.76, 0.86, 0.90);
	vec3 lit = spray_tint * (mist_sky_fill * (1.08 + 0.22 * UV.y) + mist_sun_color * (0.24 + forward_scatter));
	ALBEDO = lit;
	ALPHA = clamp(alpha, 0.0, 0.46);
}
