shader_type spatial;
render_mode cull_disabled;
#include "res://world/materials/impasto.gdshaderinc"

uniform float rain : hint_range(0,1);
uniform float current : hint_range(0,1) = 0.3;
instance uniform float rough_finish = 0.66;
instance uniform float metal_finish = 0.0;
instance uniform bool kelp = false;

void vertex() {
    vec3 world = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz;
    if (kelp) {
        float sway = COLOR.a * COLOR.a * current;
        VERTEX.x += sway * (0.065*sin(TIME*1.3+world.z) + 0.018*sin(TIME*2.1+world.x));
    }
    paint_position = world / BRUSH_TILE_METRES;
    paint_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}
void fragment() {
    PaintSample stroke = oil_paint();
    ALBEDO = broken_color(pow(COLOR.rgb,vec3(2.2)),stroke.pigment) * (1.0-0.20*rain);
    ROUGHNESS = clamp(rough_finish+(stroke.ridge-0.5)*0.12-rain*0.18,0.09,1.0);
    METALLIC = metal_finish;
    NORMAL = bristle_normal(NORMAL,VIEW_MATRIX,stroke,0.36);
}
