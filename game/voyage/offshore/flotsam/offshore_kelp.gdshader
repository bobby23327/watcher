shader_type spatial;
render_mode cull_disabled, skip_vertex_transform;
#include "res://world/weather/offshore_float_surface.gdshaderinc"

uniform sampler2D pigment_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float kelp_clock = 0.0;
varying float coverage;
varying float flutter;

void vertex() {
	float phase = INSTANCE_CUSTOM.y + UV2.x * TAU;
	float motion = kelp_clock * (1.0 + 0.32 * UV2.x) + phase - UV.y * 4.0;
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec2 travel = normalize(MODEL_MATRIX[2].xz);
	world.xz += travel * sin(motion) * UV.y * 0.17;
	flutter = cos(motion) * UV.y;
	world.y += offshore_float_height(world.xz) + flutter * 0.058;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	vec3 face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	NORMAL = mat3(VIEW_MATRIX) * normalize(face + vec3(travel.x, 0.0, travel.y) * flutter * 0.12);
	coverage = INSTANCE_CUSTOM.x;
}

void fragment() {
	vec3 pigment = texture(pigment_map, UV * vec2(0.7, 1.6)).rgb;
	float midrib = 1.0 - smoothstep(0.012, 0.11, abs(UV.x - 0.5));
	float edge = smoothstep(0.24, 0.49, abs(UV.x - 0.5));
	ALBEDO = COLOR.rgb * (0.55 + pigment * 0.78) * (1.0 + midrib * 0.17 - edge * 0.185);
	BACKLIGHT = ALBEDO * 0.22;
	ROUGHNESS = 0.47 + edge * 0.10 + flutter * 0.043;
	SPECULAR = 0.36;
	ALPHA = coverage;
	ALPHA_HASH_SCALE = 1.0;
}
