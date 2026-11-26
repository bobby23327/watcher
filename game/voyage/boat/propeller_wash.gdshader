shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, shadows_disabled, unshaded;

uniform float wash_strength : hint_range(0.0, 1.0) = 0.0;

float wash_noise(vec2 point) {
    vec2 cell = floor(point);
    vec2 blend = smoothstep(vec2(0.0), vec2(1.0), fract(point));
    vec4 seeds = dot(cell, vec2(14.74, 73.28)) + vec4(0.0, 14.74, 73.28, 88.02);
    vec4 noise = fract(sin(seeds) * 15372.37);
    return mix(mix(noise.x, noise.y, blend.x), mix(noise.z, noise.w, blend.x), blend.y);
}

void fragment() {
    float along = UV.y;
    float lateral = abs(UV.x - 0.5);
    float width = mix(0.075, 0.43, along);
    float wake = 1.0 - smoothstep(width * 0.72, width, lateral);
    wake *= smoothstep(0.0, 0.12, along) * (1.0 - smoothstep(0.15, 1.0, along));
    vec2 current = vec2(UV.x * 21.0, along * 18.0 - TIME * 6.0);
    float foam = smoothstep(0.35, 0.81, wash_noise(current));
    ALBEDO = vec3(0.74, 0.82, 0.79);
    ALPHA = wake * foam * wash_strength * 0.62;
}
