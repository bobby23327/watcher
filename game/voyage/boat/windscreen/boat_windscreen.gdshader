shader_type spatial;
render_mode blend_mix, cull_disabled, depth_draw_never, shadows_disabled, specular_schlick_ggx;

uniform sampler2D sweep_history : filter_linear, repeat_disable;
uniform vec2 wiper_pivot;
uniform vec4 sweep_bounds;
uniform vec3 blade_motion;
uniform vec4 film;
uniform vec2 cabin_fog;
uniform vec2 end_ridges;
uniform int splash_count;
uniform vec4 splash_patches[4];

varying vec2 pane_point;
varying vec3 pane_x;
varying vec3 pane_y;
varying vec3 pane_z;

vec2 pane_hash(vec2 point) {
	vec3 p = fract(point.xyx * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.xx + p.yz) * p.zy);
}

float pane_noise(vec2 point) {
	vec2 cell = floor(point);
	vec2 part = fract(point);
	part = part * part * (3.0 - 2.0 * part);
	return mix(
		mix(pane_hash(cell).x, pane_hash(cell + vec2(1, 0)).x, part.x),
		mix(pane_hash(cell + vec2(0, 1)).x, pane_hash(cell + vec2(1, 1)).x, part.x),
		part.y);
}

vec2 sweep_polar(vec2 point) {
	vec2 arm = point - wiper_pivot;
	float radius = length(arm);
	float angle = radius > 0.0001 ? atan(arm.y, arm.x) : sweep_bounds.x;
	return vec2(sweep_bounds.x + mod(angle - sweep_bounds.x, TAU), radius);
}

float blade_radius_mask(float radius, float edge) {
	return smoothstep(sweep_bounds.z, sweep_bounds.z + edge, radius)
		* (1.0 - smoothstep(sweep_bounds.w - edge, sweep_bounds.w, radius));
}

float clearance(vec2 polar, float radius_mask, float pixel_size) {
	float angle_pixel = max(0.005, pixel_size / max(0.1, polar.y));
	float angular_mask = smoothstep(sweep_bounds.x - angle_pixel, sweep_bounds.x + angle_pixel, polar.x)
		* (1.0 - smoothstep(sweep_bounds.y - angle_pixel, sweep_bounds.y + angle_pixel, polar.x));
	float sector = (polar.x - sweep_bounds.x) / (sweep_bounds.y - sweep_bounds.x);
	return texture(sweep_history, vec2(sector, 0.5)).r * radius_mask * angular_mask;
}

float splash_water(vec2 point) {
	float wet = 0.0;
	float breakup = pane_hash(floor(point * 53.0)).x;
	for (int i = 0; i < 4; i++) {
		vec4 patch = splash_patches[i];
		if (patch.z > 0.0) {
			vec2 offset = point - patch.xy + vec2(film.w * 0.12, (1.0 - patch.z) * 0.19);
			vec2 scale = vec2(1.10, 0.67);
			float reach = length(offset * scale) / patch.w + 0.14 * breakup;
			wet = max(wet, patch.z * (1.0 - smoothstep(0.27, 1.04, reach)));
		}
	}
	return wet;
}

vec3 drop_shape(vec2 point, float water, float pixel_size) {
	const float CELLS_PER_METER = 31.0;
	vec2 cells = point * CELLS_PER_METER;
	vec2 random = pane_hash(floor(cells));
	vec2 offset = fract(cells) - mix(vec2(0.27), vec2(0.73), random);
	float radius = mix(0.074, 0.21, random.y * random.y);
	vec2 shape = offset * vec2(1.05, 0.88) / radius;
	float radial = length(shape);
	float antialias = clamp(pixel_size * CELLS_PER_METER / radius, 0.04, 1.10);
	float wet = smoothstep(0.0, 0.19, water - random.x * 0.69);
	float profile = wet * (1.0 - smoothstep(0.76 - antialias * 0.42, 1.0 + antialias * 0.42, radial));
	profile *= 1.0 - smoothstep(0.57, 1.10, antialias);
	return vec3(profile, shape * profile);
}

vec3 trickle_shape(vec2 point, float water, float pixel_size) {
	vec2 shifted = point - film.yz;
	shifted.x += film.w * shifted.y * 0.28;
	vec2 cells = shifted * vec2(28.0, 5.1);
	vec2 lane = pane_hash(vec2(floor(cells.x), -5.0));
	float offset = fract(cells.x) - mix(0.28, 0.72, lane.x);
	float trail = fract(cells.y + lane.y);
	float wet = smoothstep(0.03, 0.38, water - lane.x * 0.70);
	float taper = smoothstep(0.12, 0.70, trail) * (1.0 - smoothstep(0.82, 0.98, trail));
	float wide = mix(0.071, 0.17, taper * lane.y);
	float edge = max(0.018, pixel_size * 20.0);
	float profile = wet * taper * (1.0 - smoothstep(wide, wide + edge, abs(offset)));
	return vec3(profile, vec2(offset * 5.0, trail - 0.68) * profile);
}

float water_ridges(vec2 polar, float radius_mask, float pixel_size) {
	float next = sin(polar.x - blade_motion.x) * polar.y * blade_motion.y;
	float far_end = abs(sin(polar.x - sweep_bounds.x) * polar.y);
	float park_end = abs(sin(polar.x - sweep_bounds.y) * polar.y);
	float edge = max(0.004, pixel_size);
	float crest = 1.0 - smoothstep(0.003, 0.008 + edge, abs(next - 0.018));
	float far_ridge = end_ridges.x * (1.0 - smoothstep(0.006, 0.015 + edge, far_end));
	float park_ridge = end_ridges.y * (1.0 - smoothstep(0.006, 0.015 + edge, park_end));
	float pushing = blade_motion.z * abs(blade_motion.y) * crest;
	return radius_mask * max(pushing, max(far_ridge, park_ridge));
}

float vent_front(vec2 point, float side, float uneven) {
	float height = clamp((point.y + 0.7575) / 1.515, 0.0, 1.0);
	float axis = side * (0.32 - height * 0.06);
	float width = mix(0.092, 0.36, height);
	float edge = abs(point.x - axis + uneven * 0.036);
	float front = cabin_fog.y * 1.12 - height + uneven * 0.055;
	return (1.0 - smoothstep(width * 0.54, width, edge)) * smoothstep(0.0, 0.18, front);
}

float condensation(vec2 point, float side) {
	if (cabin_fog.x < 0.0005) return 0.0;
	float coarse = pane_noise(point * 8.6);
	float vapor = mix(0.60, 1.0, coarse) * (0.84 + 0.16 * pane_hash(floor(point * 215.0)).x);
	float bank = 0.90 + 0.10 * smoothstep(-0.36, 0.72, point.y);
	float cleared = max(vent_front(point, -1.0, coarse - 0.5), vent_front(point, 1.0, coarse - 0.5));
	return cabin_fog.x * vapor * bank * side * (1.0 - 0.97 * cleared);
}

void vertex() {
	pane_point = VERTEX.xy;
	pane_x = normalize(MODELVIEW_NORMAL_MATRIX * vec3(1.0, 0.0, 0.0));
	pane_y = normalize(MODELVIEW_NORMAL_MATRIX * vec3(0.0, 1.0, 0.0));
	pane_z = normalize(MODELVIEW_NORMAL_MATRIX * vec3(0.0, 0.0, 1.0));
}

void fragment() {
	float pixel_size = max(length(dFdx(pane_point)), length(dFdy(pane_point)));
	float wet = 0.0;
	float ridge = 0.0;
	float foam = 0.0;
	vec3 detail = vec3(0.0);
	if (film.x > 0.003 || splash_count > 0 || max(end_ridges.x, end_ridges.y) > 0.004) {
		vec2 polar = sweep_polar(pane_point);
		float radius_mask = blade_radius_mask(polar.y, max(0.008, pixel_size));
		float remaining = 1.0 - clearance(polar, radius_mask, pixel_size);
		float splash = splash_count > 0 ? splash_water(pane_point) : 0.0;
		wet = max(film.x, splash) * remaining;
		ridge = water_ridges(polar, radius_mask, pixel_size);
		foam = splash * remaining;
		detail = drop_shape(pane_point, wet, pixel_size) + trickle_shape(pane_point, wet, pixel_size);
	}
	float inside = step(0.0, dot(VIEW, pane_z));
	float mist = condensation(pane_point, mix(0.74, 1.0, inside));
	float grazing = pow(1.0 - clamp(abs(dot(VIEW, pane_z)), 0.0, 1.0), 4.0);
	vec3 bumps = (pane_x * detail.y + pane_y * detail.z) * 0.48;
	NORMAL = normalize(mix(-pane_z, pane_z, inside) + bumps * mix(1.0, -1.0, inside));
	ALBEDO = mix(vec3(0.65, 0.81, 0.80), vec3(0.77, 0.84, 0.85), clamp(mist + foam * 0.40, 0.0, 1.0));
	ROUGHNESS = clamp(0.15 + mist * 0.75 + foam * 0.32 - detail.x * 0.08, 0.075, 0.9);
	SPECULAR = mix(0.27 + wet * 0.34 + detail.x * 0.21, 0.14, mist);
	ALPHA = clamp(0.035 + grazing * 0.10 + wet * 0.12 + detail.x * 0.25 + ridge * 0.29 + foam * 0.23 + mist * 0.64, 0.0, 0.85);
}
