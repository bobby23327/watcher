shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, skip_vertex_transform;

uniform vec4 signal_color : source_color = vec4(1.0);
instance uniform float fog_density = 0.0;
const float HALO_RADIUS_METERS = 0.68;
const float HALO_RADIUS_PIXELS = 7.0;
const float BEACON_RADIANCE = 12.0;
const float SIGNAL_EXTINCTION_SCALE = 0.55;
varying flat float transmission;

void vertex() {
	vec3 center = MODELVIEW_MATRIX[3].xyz;
	float clip_w = abs((PROJECTION_MATRIX * vec4(center, 1.0)).w);
	vec2 projection_scale = abs(vec2(PROJECTION_MATRIX[0][0], PROJECTION_MATRIX[1][1]));
	vec2 pixel_radius = (2.0 * HALO_RADIUS_PIXELS * clip_w) / (projection_scale * VIEWPORT_SIZE);
	float radius_m = HALO_RADIUS_METERS * length(MODEL_MATRIX[0].xyz);
	VERTEX = center + vec3(VERTEX.xy * max(vec2(radius_m), pixel_radius), 0.0);
	// Apply extinction to emitted light alone so the additive halo doesn't add airlight again.
	transmission = exp(-length(center) * fog_density * SIGNAL_EXTINCTION_SCALE);
}

void fragment() {
	float radius = length(UV * 2.0 - 1.0);
	float core = 1.0 - smoothstep(0.18, 0.50, radius);
	float halo = pow(max(1.0 - radius, 0.0), 3.0);
	ALBEDO = signal_color.rgb * (BEACON_RADIANCE * transmission);
	ALPHA = 0.76 * core + 0.24 * halo;
}
