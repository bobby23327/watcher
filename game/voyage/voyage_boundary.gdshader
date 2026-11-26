shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;

uniform float reveal : hint_range(0.0, 1.0) = 0.0;
uniform float observer_offset = 0.0;
uniform vec2 terminal_ends = vec2(0.0);
uniform vec2 contact_point = vec2(0.0);
uniform float contact_age : hint_range(0.0, 1.0) = 1.0;
uniform vec3 field_color : source_color = vec3(0.19, 0.75, 0.95);

void fragment() {
	vec2 field = UV * 2.0 - 1.0;
	vec2 observer = vec2(field.x - observer_offset, field.y);
	float along = mix(1.0 - smoothstep(0.55, 1.0, abs(field.x)), 1.0, field.x < 0.0 ? terminal_ends.x : terminal_ends.y);
	float edge = along * (1.0 - smoothstep(0.30, 1.0, abs(field.y)));
	float pulse = sin(field.x * 23.0 + field.y * 17.0 + TIME * 2.6);
	float curtain = pow(0.5 + 0.5 * sin(field.x * 92.0 + pulse * 1.6 + TIME), 6.0);
	float wave = 0.5 + 0.5 * cos(length(observer * vec2(1.0, 0.22)) * 100.0 - TIME * 4.5);
	float near_surface = smoothstep(0.76, 1.0, reveal);
	float radius = length((field - contact_point) * vec2(1.0, 0.2));
	float shock = (1.0 - smoothstep(0.002, 0.016, abs(radius - contact_age * 0.26))) * (1.0 - contact_age);
	ALBEDO = field_color * (0.65 + 0.4 * curtain + 0.45 * near_surface * wave + shock);
	ALPHA = edge * reveal * (0.12 + 0.27 * curtain + 0.10 * near_surface * wave + 0.32 * shock);
}
