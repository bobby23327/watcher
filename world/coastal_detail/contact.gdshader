shader_type spatial;
render_mode cull_disabled;
#include "res://world/materials/impasto.gdshaderinc"

uniform float rain : hint_range(0,1);
uniform bool capillary = false;
uniform bool pool = false;
varying vec3 site;
void vertex() {
    site = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz;
    paint_position = site / BRUSH_TILE_METRES;
    paint_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}
void fragment() {
    PaintSample stroke = oil_paint();
    float grain = stroke.ridge;
    float wet = clamp(COLOR.r + 0.32*rain,0.0,1.0);
    vec3 pigment = mix(vec3(0.105,0.10,0.083),vec3(0.035,0.042,0.041),wet);
    pigment = mix(pigment,vec3(0.078,0.096,0.044),COLOR.g*(0.67+0.30*grain));
    pigment = mix(pigment,vec3(0.45,0.43,0.36),COLOR.b*(0.61+0.39*grain));
    ALBEDO = broken_color(pigment,stroke.pigment);
    ROUGHNESS = mix(0.87,0.28,wet)*(1.0-0.78*float(pool));
    SPECULAR = pool ? 0.82 : 0.48;
    NORMAL = bristle_normal(NORMAL,VIEW_MATRIX,stroke,pool ? 0.04 : 0.57);
    ALPHA = capillary ? COLOR.a*(0.78+0.18*grain) : COLOR.a;
}
