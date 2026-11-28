shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/fft_sampling.gdshaderinc"

uniform vec2 probe_center;
uniform float probe_width;
uniform float probe_span;
uniform float probe_clock;

void fragment() {
    vec2 parcel = probe_center + (UV - 0.5) * probe_width;
    vec3 displacement;
    vec2 gradient;
    mat2 mapping;
    vec4 compression;
    sample_fft_orbits(parcel, probe_span, probe_clock, 1.0, 1.0, true, displacement, gradient, mapping, compression);
    COLOR = vec4(displacement, 1.0);
}
