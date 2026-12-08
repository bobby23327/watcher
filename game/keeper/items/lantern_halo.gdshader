shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, ambient_light_disabled;

uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;

// Driven per-instance by HurricaneLanternItem.
// x: effective halo radiance (0 when unlit/daylight-suppressed), y: outer mist spread (0..1), z: flicker warmth (0..1), w: unused.
instance uniform vec4 halo_state = vec4(1.0, 0.25, 0.5, 0.0);

const vec3 INNER_COLOR = vec3(1.0, 0.56, 0.16);
const vec3 OUTER_COLOR = vec3(0.95, 0.36, 0.08);
const vec3 MIST_COLOR = vec3(0.92, 0.48, 0.18);

varying float camera_fade;

void vertex() {
	// Camera-facing billboard anchored at the lantern wick, preserving local scale cleanly.
	vec3 scale = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
		INV_VIEW_MATRIX[0] * scale.x,
		INV_VIEW_MATRIX[1] * scale.y,
		INV_VIEW_MATRIX[2] * scale.z,
		MODEL_MATRIX[3]
	);
	vec3 view_origin = MODELVIEW_MATRIX[3].xyz;
	// Fade softly if the camera gets very close (e.g. inspecting chest hooks or macro closeups) so the halo never veils the glass.
	camera_fade = smoothstep(0.28, 0.50, length(view_origin));
	VERTEX.z += 0.015;
}

void fragment() {
	float strength = max(halo_state.x, 0.0) * camera_fade;
	if (strength <= 0.001) discard;

	vec2 centered = UV * 2.0 - 1.0;
	float r2 = dot(centered, centered);
	if (r2 >= 1.0) discard;

	// Soft depth fade prevents hard intersection seams against walls, railings, or sleeves.
	float depth_soft = 1.0;
	float raw_depth = textureLod(depth_texture, SCREEN_UV, 0.0).r;
	if (raw_depth > 0.000001) {
		vec4 hit = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, mix(CLIP_SPACE_FAR, 1.0, raw_depth), 1.0);
		float scene_depth = -hit.z / max(hit.w, 1e-6);
		float halo_depth = -VERTEX.z;
		depth_soft = smoothstep(-0.08, 0.24, scene_depth - halo_depth);
	}

	// Smooth window reaches exact zero at the quad edge so no square footprint can ever appear.
	float edge_window = 1.0 - r2;
	edge_window *= edge_window;

	float mist = clamp(halo_state.y, 0.0, 1.0);
	float warmth = clamp(halo_state.z, 0.0, 1.0);

	// Gently hollow out the immediate flame core so the halo wraps the lantern air without washing out the visible flame.
	float core_preserve = mix(0.28, 1.0, smoothstep(0.01, 0.14, r2));
	float inner_corona = exp(-r2 * 14.0) * 0.105 * core_preserve;
	float mid_aura = exp(-r2 * 4.4) * 0.095;
	float mist_veil = exp(-r2 * 2.1) * mix(0.032, 0.13, mist);

	vec3 core_tint = mix(OUTER_COLOR, INNER_COLOR, 0.45 + 0.55 * warmth);
	vec3 radiance = core_tint * inner_corona
		+ mix(OUTER_COLOR, MIST_COLOR, mist) * (mid_aura + mist_veil);

	ALBEDO = radiance * edge_window * depth_soft * strength;
}
