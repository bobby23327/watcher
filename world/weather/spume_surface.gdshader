shader_type spatial;
render_mode cull_disabled, skip_vertex_transform, depth_prepass_alpha;

uniform float particle_lifetime_s = 4.2;
uniform sampler2DArray torn_crest : source_color, repeat_disable, filter_linear_mipmap;

const vec2 FOAM_SIZE_M = vec2(0.042, 0.12);
const vec2 FLIGHT_FADE_M = vec2(0.48, 1.55);
const vec2 CONTACT_FADE_M = vec2(0.12, 0.48);
// Each window cuts through a different torn edge of a crest texture.
const vec2 TORN_EDGE[6] = {
    vec2(0.65, 0.26), vec2(0.80, 0.56), vec2(0.74, 0.50),
    vec2(0.23, 0.74), vec2(0.32, 0.26), vec2(0.80, 0.38)
};

varying flat float kelp;
varying flat float spin;
varying flat float foam_visibility;
varying flat float fray;

void vertex() {
    kelp = INSTANCE_CUSTOM.w;
    spin = INSTANCE_CUSTOM.x;
    float age = INSTANCE_CUSTOM.z;
    float life = age / max(0.01, COLOR.g * particle_lifetime_s);
    bool caught = INSTANCE_CUSTOM.y > 0.0;
    float roll = 6.283 * spin + (caught ? 0.0 : age * (4.3 + 5.6 * spin));
    float size_m = mix(mix(FOAM_SIZE_M.x, FOAM_SIZE_M.y, spin), 0.11 + 0.19 * spin, kelp);
    size_m *= 1.0 - smoothstep(0.83, 1.0, life);
    vec2 quad = VERTEX.xy * vec2(mix(1.65, 2.6, kelp), mix(1.0, 0.48, kelp));
    quad.y *= mix(0.74, 1.0, cos(roll * 0.8) * 0.5 + 0.5);
    float sine = sin(roll), cosine = cos(roll);
    vec2 patch = mat2(vec2(cosine, sine), vec2(-sine, cosine)) * quad * size_m;
    VERTEX = MODELVIEW_MATRIX[3].xyz + vec3(patch, 0.0);
    NORMAL = normalize(vec3(0.25 * sine, 0.35 * cosine, 1.0));
    fray = caught ? 0.0 : smoothstep(0.18, 0.90, life) * mix(0.08, 0.34, spin);
    vec2 fade_m = caught ? CONTACT_FADE_M : FLIGHT_FADE_M;
    foam_visibility = smoothstep(fade_m.x, fade_m.y, -MODELVIEW_MATRIX[3].z)
        * (1.0 - 0.45 * smoothstep(0.38, 0.94, life));
}

vec4 foam_fragment(vec2 local) {
    int layer = min(int(spin * 6.0), 5);
    vec2 uv = TORN_EDGE[layer] + local * vec2(0.14, 0.20);
    vec4 lace = texture(torn_crest, vec3(uv, float(layer)));
    float fiber = dot(lace.rgb, vec3(0.213, 0.715, 0.072));
    float edge = 1.0 - smoothstep(0.51, 1.0, length(local) + 0.14 * (0.50 - fiber));
    float opacity = lace.a * edge * foam_visibility * mix(0.37, 0.77, fiber);
    opacity *= smoothstep(fray, fray + 0.15, lace.a);
    return vec4(mix(vec3(0.52, 0.59, 0.57), vec3(0.91, 0.93, 0.90), fiber), opacity);
}

void fragment() {
    vec2 local = UV * 2.0 - 1.0;
    if (kelp > 0.5) {
        if (length(local + vec2(0.06, 0.13) * sin(local.yx * 8.0 + spin * 9.0)) > 0.88) discard;
        ALBEDO = mix(vec3(0.085, 0.091, 0.026), vec3(0.22, 0.19, 0.06), spin);
        ALPHA = 1.0;
    } else {
        if (foam_visibility <= 0.0) discard;
        vec4 foam = foam_fragment(local);
        if (foam.a < 0.003) discard;
        ALBEDO = foam.rgb;
        ALPHA = foam.a;
    }
    ROUGHNESS = mix(0.58, 0.31, kelp);
    SPECULAR = 0.35;
}
