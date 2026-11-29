shader_type spatial;
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"

uniform sampler2D cabin_atlas : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
instance uniform vec3 compass_pivot;
instance uniform vec3 compass_axis = vec3(0.0, 0.847, 0.532);
instance uniform vec3 pendulum_pivot;
instance uniform vec3 key_pivot;
instance uniform vec4 cabin_dials;
instance uniform vec4 cabin_accessories;
instance uniform float cabin_voltage = 1.0;

vec3 rotate_axis(vec3 v, vec3 axis, float angle) {
	float c = cos(angle);
	float s = sin(angle);
	return v * c + cross(axis, v) * s + axis * dot(axis, v) * (1.0 - c);
}

void pivot_axis(inout vec3 p, inout vec3 n, vec3 pivot, vec3 axis, float angle) {
	p = pivot + rotate_axis(p - pivot, axis, angle);
	n = rotate_axis(n, axis, angle);
}

void bend_chart(inout vec3 p, inout vec3 n, float edge) {
	float across = clamp((p.x + 0.101) / 0.18, 0.0, 1.0);
	float wrinkle = 0.38 + 0.62 * sin(across * 3.141593);
	float height = cabin_accessories.z + cabin_accessories.w * wrinkle;
	p.y += edge * edge * height;
	n = normalize(n + vec3(-edge * edge * cabin_accessories.w * 10.82 * cos(across * 3.141593),
		0.0, -2.0 * edge * height / 0.197));
}

void vertex() {
	paint_position = VERTEX.zyx / BRUSH_TILE_METRES;
	paint_face = NORMAL.zyx;
	// UV2 carries the animated part and the chart's distance from its clip in the shared opaque mesh.
	int part = int(round(UV2.x));
	vec3 x = vec3(1.0, 0.0, 0.0);
	vec3 z = vec3(0.0, 0.0, 1.0);
	if (part == 1) {
		pivot_axis(VERTEX, NORMAL, compass_pivot, compass_axis, cabin_dials.x);
		pivot_axis(VERTEX, NORMAL, compass_pivot, x, cabin_dials.z);
		pivot_axis(VERTEX, NORMAL, compass_pivot, z, cabin_dials.w);
	} else if (part == 2) {
		pivot_axis(VERTEX, NORMAL, pendulum_pivot, z, cabin_dials.y);
	} else if (part == 3) {
		pivot_axis(VERTEX, NORMAL, key_pivot, z, cabin_accessories.x);
		pivot_axis(VERTEX, NORMAL, key_pivot, x, -cabin_accessories.y);
	} else if (part == 4) {
		bend_chart(VERTEX, NORMAL, UV2.y);
	}
}

void fragment() {
	ivec2 tile = ivec2(clamp(floor(UV * 4.0), vec2(0.0), vec2(3.0)));
	int swatch = tile.x + tile.y * 4;
	bool metal = swatch == 8 || swatch == 12 || swatch == 14;
	vec3 pigment = texture(cabin_atlas, UV).rgb;
	PaintSample stroke = broad_oil_paint(0.115);
	stroke.slope = stroke.slope.zyx;
	ALBEDO = laid_pigment(pigment, stroke, metal ? 0.36 : 0.52);
	ROUGHNESS = (metal ? 0.37 : 0.64) + 0.12 * (0.5 - stroke.ridge);
	METALLIC = metal ? 0.54 : 0.0;
	SPECULAR = 0.47;
	NORMAL = bristle_normal(NORMAL, VIEW_MATRIX * MODEL_MATRIX, stroke, metal ? 0.18 : 0.32);
	float luminous_ink = smoothstep(0.12, 0.66, max(pigment.r, max(pigment.g, pigment.b)));
	float backlight = swatch <= 5 || swatch == 15 ? 0.22 : (swatch == 6 ? 0.065 : 0.0);
	EMISSION = pigment * vec3(1.0, 0.77, 0.51) * (luminous_ink * backlight * cabin_voltage * cabin_voltage);
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	painted_form_strength = metal ? 0.43 : 0.77;
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
}
