shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back, shadows_disabled;
uniform vec4 beam_color : source_color = vec4(1.0,0.79,0.43,1.0);
uniform float density : hint_range(0.0,1.0) = 0.46;
varying float distance_along_beam;

void vertex() {
    distance_along_beam = -VERTEX.z;
}

void fragment() {
    float axial_fade = exp(-distance_along_beam/285.0);
    float edge = pow(abs(dot(normalize(NORMAL),normalize(VIEW))),1.5);
    float dust = 0.90+0.10*sin(distance_along_beam*0.12+TIME*0.44);
    ALBEDO = beam_color.rgb;
    ALPHA = density*edge*axial_fade*dust;
}
