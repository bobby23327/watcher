shader_type spatial;
render_mode unshaded, shadows_disabled, blend_add, depth_draw_never;

uniform float leader = 0.0;
uniform float core = 0.0;
uniform float branches = 0.0;
varying flat vec4 channel;
varying float path_position;

void vertex() {
	// Preserve the line integral when the channel is narrower than a pixel on the observer or mirror.
	float depth = -(MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).z;
	float perspective = PROJECTION_MATRIX[3][3] == 0.0 ? max(depth, 0.0) : 1.0;
	float pixel_width = 2.0 * perspective / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
	float diameter = 2.0 * length(MODEL_MATRIX[0].xyz);
	float coverage = clamp(diameter / max(1.6 * pixel_width, 0.0001), 0.04, 1.0);
	VERTEX.xz /= coverage;
	path_position = INSTANCE_CUSTOM.x + VERTEX.y * INSTANCE_CUSTOM.a;
	channel = vec4(INSTANCE_CUSTOM.rgb, coverage);
}

void fragment() {
	float radiance = mix(core, branches * 0.56, channel.y) * channel.z * channel.w;
	float tip = 1.0 - smoothstep(leader, leader + 0.065, path_position);
	ALPHA = tip * smoothstep(0.0, 0.018, radiance);
	float chord = abs(dot(normalize(NORMAL), normalize(VIEW)));
	vec3 plasma = mix(vec3(0.31, 0.46, 0.90), vec3(0.90, 0.95, 1.0), chord);
	ALBEDO = plasma * (72.0 * radiance * (0.38 + 0.62 * chord));
}
