global uniform float u_ui_paper_white;
uniform vec3 u_panel_map_x = vec3(1.0, 0.0, 0.0);
uniform vec3 u_panel_map_y = vec3(0.0, 1.0, 0.0);
uniform vec2 u_origin_uv = vec2(0.5);
uniform float u_panel_aspect = 1.0;
uniform float u_active_radius = 0.0;
uniform float reduce_motion = 0.0;
uniform float u_content_retreat = 0.0;
varying vec2 liquid_point;

void vertex() {
	vec3 point = vec3((MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy, 1.0);
	liquid_point = vec2(dot(u_panel_map_x, point), dot(u_panel_map_y, point));
}

float rounded_box(vec2 point, vec2 half_size, float corner) {
	vec2 offset = abs(point) - half_size + corner;
	return length(max(offset, 0.0)) + min(max(offset.x, offset.y), 0.0) - corner;
}

vec2 panel_half_size() {
	return vec2(u_panel_aspect, 1.0) * 0.5;
}

vec2 ink_origin() {
	return (u_origin_uv * 2.0 - 1.0) * panel_half_size();
}

float drop_morph(float progress) {
	// Keep the impact circular through the first 50 ms of the nominal opening curve.
	float shape = smoothstep(0.06, 0.58, progress) * smoothstep(0.554, 0.78, progress);
	return mix(1.0, shape, (1.0 - reduce_motion));
}

vec2 drop_center(float progress, float morph) {
	vec2 half_size = panel_half_size();
	float circle_radius = min(half_size.x, half_size.y) * 0.79 * progress;
	vec2 bounded = clamp(ink_origin(), -half_size + circle_radius, half_size - circle_radius);
	return mix(bounded, ink_origin() * (1.0 - progress), morph);
}

float liquid_front(vec2 point, float progress) {
	vec2 half_size = panel_half_size();
	float morph = drop_morph(progress);
	vec2 local = point - drop_center(progress, morph);
	float circle = length(local) - min(half_size.x, half_size.y) * 0.79 * progress;
	float box = rounded_box(local, half_size * progress, min(half_size.x, half_size.y) * 0.15 * progress);
	return mix(circle, box, morph);
}

float layer_front(vec2 point, float inset) {
	return liquid_front(point, u_active_radius) + inset + u_content_retreat;
}

vec3 paper_light(vec3 color) {
	vec3 exposed = color * max(0.0, u_ui_paper_white);
	float peak = max(exposed.r, max(exposed.g, exposed.b));
	float excess = max(0.0, peak - 0.67);
	float soft_peak = min(peak, 0.67) + excess / (1.0 + 2.8 * excess);
	return exposed * (soft_peak / max(peak, 0.0001));
}
