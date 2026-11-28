shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#define MODEL_SURFACE_PAINT
#define MODEL_PAINT_DIRECT
#include "res://world/materials/model_paint/brush_planes.gdshaderinc"
#include "res://world/materials/model_paint/burley_light.gdshaderinc"

uniform vec4 base_colour : source_color = vec4(1.0);
uniform sampler2D colour_map : source_color, hint_default_white, filter_linear_mipmap_anisotropic;
uniform float roughness : hint_range(0.0, 1.0) = 0.72;
uniform float metalness : hint_range(0.0, 1.0) = 0.0;
uniform float brush_size : hint_range(0.05, 16.0, 0.05) = 1.0;
uniform float brush_strength : hint_range(0.0, 1.0) = 1.0;
uniform bool use_skin_uv = false;

void vertex() {
	mp_stroke_anchor = (use_skin_uv ? vec3(UV * 1.7, 0.51) : VERTEX) / brush_size;
}

void fragment() {
	MpBrushSample stroke = mp_sample(mp_stroke_anchor, VERTEX);
	vec3 base = base_colour.rgb * texture(colour_map, UV).rgb;
	ALBEDO = base;
	ROUGHNESS = roughness;
	METALLIC = metalness;
	vec3 smooth_normal = NORMAL;
	mp_finish(stroke, ALBEDO, NORMAL, ROUGHNESS, METALLIC);
	ALBEDO = mix(base, ALBEDO, brush_strength);
	NORMAL = normalize(mix(smooth_normal, NORMAL, brush_strength));
	mp_surface_specular = SPECULAR;
	mp_diffuse_weight = brush_strength * mix(0.30, 0.78, ROUGHNESS) * (1.0 - METALLIC * 0.58);
}
