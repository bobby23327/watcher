uniform sampler2D shore_film_previous : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D shore_film_current : hint_default_black, repeat_disable, filter_linear;
uniform mat4 coast_from_mesh;
uniform vec4 shore_film_grid;
uniform vec3 shore_film_layers;
uniform vec2 shore_film_period = vec2(0.0, 1.0);
uniform float shore_film_clock = 0.0;

vec2 shore_film_slice(vec2 pixels, float layer, float blend) {
	float side = shore_film_grid.w;
	vec2 uv = vec2(pixels.x, pixels.y + layer * side) / vec2(side, side * shore_film_layers.z);
	vec2 previous = textureLod(shore_film_previous, uv, 0.0).rg;
	return mix(previous, textureLod(shore_film_current, uv, 0.0).rg, blend);
}

vec2 wall_water(vec3 mesh_point) {
	if (shore_film_layers.z < 1.0) { return vec2(0.0); }
	vec3 coast = (coast_from_mesh * vec4(mesh_point, 1.0)).xyz;
	float layer = (coast.y - shore_film_layers.x) / shore_film_layers.y;
	vec2 pixels = (coast.xz - shore_film_grid.xy) / shore_film_grid.z;
	float side = shore_film_grid.w;
	if (layer < 0.0 || layer >= shore_film_layers.z - 1.0 || any(lessThan(pixels, vec2(0.5)))
			|| any(greaterThan(pixels, vec2(side - 0.5)))) { return vec2(0.0); }
	float blend = clamp((shore_film_clock - shore_film_period.x) / shore_film_period.y, 0.0, 1.0);
	return mix(shore_film_slice(pixels, floor(layer), blend), shore_film_slice(pixels, ceil(layer), blend), fract(layer));
}

float crack_water(vec2 water, float wash, float seam, float ridge, float height) {
	float joint = 1.0 - smoothstep(0.018, 0.13, abs(wash - 0.50) + 0.08 * (ridge - 0.5));
	float capillary = max(joint, seam * 0.45);
	float rivulet = 0.5 + 0.5 * cos(height * 3.3 + shore_film_clock * 4.6 + 7.2 * wash);
	// Absorbed water outlasts the reflective sheet. Joints continue to glint as it drains.
	return clamp(water.y * (0.66 + 0.34 * capillary)
		+ water.x * water.x * capillary * (0.18 + 0.24 * rivulet), 0.0, 1.0);
}
