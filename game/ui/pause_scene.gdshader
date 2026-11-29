shader_type canvas_item;
render_mode unshaded;

uniform sampler2D sharp_frame : filter_linear, repeat_disable;
uniform sampler2D mist_frame : filter_linear, repeat_disable;

void fragment() {
    vec2 raster = vec2(textureSize(sharp_frame, 0));
    float aspect = raster.x / raster.y;
    float screen_aspect = SCREEN_PIXEL_SIZE.y / SCREEN_PIXEL_SIZE.x;
    vec2 cover = min(vec2(screen_aspect / aspect, aspect / screen_aspect), vec2(1.0));
    vec2 uv = (UV - 0.5) * cover + 0.5;
    float left_mist = 1.0 - smoothstep(0.27, 0.57, UV.x);
    float rim_mist = smoothstep(0.62, 1.0, length((UV - vec2(0.68, 0.49)) / vec2(0.60, 0.69)));
    vec3 sharp = texture(sharp_frame, uv).rgb;
    vec3 mist = texture(mist_frame, uv).rgb;
    COLOR = vec4(mix(sharp, mist, max(left_mist, rim_mist * 0.82)), 1.0);
}
