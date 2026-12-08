shader_type spatial;
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"

uniform sampler2D cabin_atlas : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
instance uniform vec3 compass_pivot;
instance uniform vec3 compass_axis = vec3(0.0, 0.9135, 0.4067);
instance uniform vec3 pendulum_pivot;
instance uniform vec3 key_pivot;
// x = clockwise needle yaw, y = inclinometer angle, z = gimbal pitch, w = gimbal roll
instance uniform vec4 cabin_dials;
instance uniform vec4 cabin_accessories;
instance uniform float compass_dip = 0.0;
instance uniform float cabin_voltage = 1.0;

varying flat float binnacle_part;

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
	// UV2.x encodes the animated part:
	// 1 = 3D magnetic needle, 2 = inclinometer pendulum, 3 = key fob, 4 = chart page,
	// 5 = outer gimbal pitch ring, 6 = inner gimbal roll ring + binnacle bowl & fixed dial.
	int part = int(round(UV2.x));
	binnacle_part = part == 1 ? 1.0 : (part == 6 ? 0.5 : 0.0);
	vec3 x = vec3(1.0, 0.0, 0.0);
	vec3 z = vec3(0.0, 0.0, 1.0);
	vec3 gimbal_fwd = normalize(cross(compass_axis, x));
	if (part == 1) {
		pivot_axis(VERTEX, NORMAL, compass_pivot, x, compass_dip);
		pivot_axis(VERTEX, NORMAL, compass_pivot, compass_axis, -cabin_dials.x);
		pivot_axis(VERTEX, NORMAL, compass_pivot, gimbal_fwd, -cabin_dials.w);
		pivot_axis(VERTEX, NORMAL, compass_pivot, x, cabin_dials.z);
	} else if (part == 5) {
		pivot_axis(VERTEX, NORMAL, compass_pivot, x, cabin_dials.z);
	} else if (part == 6) {
		pivot_axis(VERTEX, NORMAL, compass_pivot, gimbal_fwd, -cabin_dials.w);
		pivot_axis(VERTEX, NORMAL, compass_pivot, x, cabin_dials.z);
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
	float peak = max(pigment.r, max(pigment.g, pigment.b));
	float v2 = cabin_voltage * cabin_voltage;
	vec3 warm = vec3(1.0, 0.82, 0.58);
	// Hooded binnacle lamp bathes the engraved teal dial (swatch 5), 3D dual-color needle (part 1), lubber mark and inner brass rim.
	if (swatch == 5) {
		float dial_ink = smoothstep(0.055, 0.34, peak);
		vec3 hood_wash = (pigment * 0.42 + vec3(0.036, 0.044, 0.036)) * warm;
		EMISSION = (hood_wash + pigment * warm * (1.25 * dial_ink)) * v2;
	} else if (binnacle_part > 0.75) {
		vec3 needle_glow = swatch == 11
			? (pigment * vec3(1.35, 0.90, 0.65) + vec3(0.14, 0.035, 0.015)) * 0.95
			: (swatch == 15 ? pigment * warm * 0.72 : pigment * warm * 0.28);
		EMISSION = needle_glow * v2;
	} else if (binnacle_part > 0.25 && (swatch == 15 || swatch == 11 || swatch == 8)) {
		vec3 bowl_glow = swatch == 15
			? pigment * vec3(1.0, 0.78, 0.45) * 1.45
			: (swatch == 11 ? (pigment * vec3(1.25, 0.85, 0.58) + vec3(0.10, 0.025, 0.012)) * 0.85 : pigment * vec3(1.0, 0.76, 0.46) * 0.09);
		EMISSION = bowl_glow * v2;
	} else {
		float luminous_ink = smoothstep(0.12, 0.66, peak);
		float backlight = swatch < 5 ? 0.24 : (swatch == 6 ? 0.065 : (swatch == 15 ? 0.28 : 0.0));
		EMISSION = pigment * vec3(1.0, 0.80, 0.56) * (luminous_ink * backlight * v2);
	}
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	painted_form_strength = metal ? 0.43 : 0.77;
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
}
