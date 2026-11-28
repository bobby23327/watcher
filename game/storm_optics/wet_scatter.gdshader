shader_type canvas_item;
render_mode unshaded, blend_add;
#include "res://game/storm_optics/glass_state.gdshaderinc"

uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear_mipmap;
varying flat vec2 source_local;
varying flat vec4 wet_light;
varying flat float phase;

float luminance(vec3 rgb) { return dot(rgb, vec3(0.2126, 0.7152, 0.0722)); }

// Find a compact highlight in the actual scene once per patch vertex. The coarse pass finds its
// neighbourhood, the two finer passes track the source as it moves across the lens.
vec2 locate_light(vec2 centre, vec2 radius_uv, float pixels_high) {
    vec2 best = centre;
    float stride = 0.56;
    for (int pass = 0; pass < 3; pass++) {
        vec2 origin = best;
        float best_value = -1.0;
        float lod = max(log2(stride * pixels_high * radius_uv.y), 0.0);
        for (int y = -2; y <= 2; y++) {
            for (int x = -2; x <= 2; x++) {
                vec2 uv = clamp(origin + vec2(float(x), float(y)) * stride * radius_uv, vec2(0.0), vec2(1.0));
                vec3 sample_light = textureLod(scene, uv, lod).rgb;
                float value = luminance(sample_light);
                if (pass == 0) value -= 0.76 * luminance(textureLod(scene, uv, lod + 2.0).rgb);
                if (value > best_value) { best = uv; best_value = value; }
            }
        }
        stride *= 0.32;
    }
    return best;
}

vec4 scatter_patch(int id) {
    int beads = textureSize(glass_particles, 0).x;
    vec2 centre;
    float seed, wet;
    if (id < beads) {
        vec4 state = texelFetch(glass_particles, ivec2(id, 1), 0);
        if (!pinned_drop(state)) return vec4(0.0);
        vec4 bead = texelFetch(glass_particles, ivec2(id, 0), 0);
        vec4 pose = displayed_bead(id, bead, state.x);
        centre = pose.xy;
        seed = bead.w;
        float threshold = seed > 0.86 ? 0.0048 : RELEASE_RADIUS;
        wet = smoothstep(threshold, threshold + 0.0029, pose.z) * smoothstep(0.015, 0.20, pose.w);
    } else {
        int slot = (id - beads) * SCATTER_TRAIL_STRIDE;
        if (slot >= textureSize(glass_trails, 0).x) return vec4(0.0);
        vec4 strip = texelFetch(glass_trails, ivec2(slot, 1), 0);
        wet = smoothstep(0.001, 0.005, max(strip.x, strip.y)) * retained_width(strip.z);
        if (wet < 0.002) return vec4(0.0);
        vec4 segment = displayed_segment(slot, strip.w);
        centre = 0.5 * (segment.xy + segment.zw);
        seed = strip.w;
    }
    return vec4(centre, 0.082 + 0.080 * fract(seed * 7.31), wet);
}

vec4 scattered_highlight(vec4 patch, vec2 size, out vec2 local) {
    float radius = patch.z;
    vec2 radius_uv = vec2(size.y / size.x, 1.0) * radius;
    vec2 centre = patch.xy;
    vec2 source = locate_light(centre, radius_uv, size.y);
    local = (source - centre) / radius_uv;
    vec3 peak = textureLod(scene, source, max(log2(radius * size.y * 0.045), 0.0)).rgb;
    vec3 surround = textureLod(scene, source, max(log2(radius * size.y * 0.90), 0.0)).rgb;
    float brightness = luminance(peak);
    float prominence = brightness - 1.24 * luminance(surround);
    float local_light = smoothstep(0.045, 0.48, prominence) * smoothstep(0.16, 0.65, brightness);
    float alignment = 1.0 - smoothstep(0.90, 1.72, length(local));
    return vec4(peak / max(1.0, brightness), local_light * alignment * patch.w);
}

void vertex() {
    vec4 patch = scatter_patch(INSTANCE_ID);
    if (patch.w > 0.002) {
        vec2 light_offset;
        wet_light = scattered_highlight(patch, vec2(textureSize(scene, 0)), light_offset);
        source_local = light_offset;
        phase = fract(patch.z * 163.7) * 6.283185;
        VERTEX = wet_light.a > 0.001 ? patch.xy * lens_size + VERTEX * (2.0 * patch.z * lens_size.y) : vec2(-1.0);
    } else {
        VERTEX = vec2(-1.0);
    }
}

void fragment() {
    vec2 p = vec2(UV.x - 0.5, 0.5 - UV.y) * 2.0;
    if (wet_light.a < 0.001 || dot(p, p) > 1.0) discard;
    float r = length(p);
    float angle = atan(p.y, p.x + 0.00001);
    vec2 light_dir = normalize(source_local + vec2(0.0001, -0.0001));
    float bent = r + 0.028 * sin(3.0 * angle + phase) + 0.026 * sin(2.0 * angle - phase);
    float face = smoothstep(-0.35, 0.93, dot(p / max(0.001, r), light_dir));
    float arc = exp(-pow((bent - 0.74) / 0.063, 2.0)) * face;
    float echo = exp(-pow((bent - 0.57) / 0.093, 2.0)) * face;
    vec2 drift = vec2(0.13 * sin(phase), 0.22 + 0.09 * cos(phase));
    vec2 offset = p - source_local - drift;
    offset.x += 0.14 * sin(offset.y * 4.6 + phase) * offset.y;
    float veil = exp(-dot(offset * vec2(1.6, 1.0), offset * vec2(1.6, 1.0)) * 3.8);
    float irregular = 0.72 + 0.28 * cos(offset.x * 6.0 + phase + 2.0 * sin(offset.y * 3.5));
    float feather = 1.0 - smoothstep(0.48, 1.0, r);
    float scatter = (0.21 * veil * irregular + 0.024 * echo) * feather + 0.054 * arc;
    COLOR = vec4(wet_light.rgb * scatter, wet_light.a);
}
