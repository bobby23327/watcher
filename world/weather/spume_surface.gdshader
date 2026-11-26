shader_type spatial;
render_mode cull_disabled, skip_vertex_transform;
uniform float particle_lifetime_s = 4.2;
varying flat float kelp;
varying flat float spin;

void vertex() {
    kelp = INSTANCE_CUSTOM.w;
    spin = INSTANCE_CUSTOM.x;
    float age = INSTANCE_CUSTOM.z;
    float roll = age * (4.3 + 5.6 * spin) + 6.283 * spin;
    if (INSTANCE_CUSTOM.y > 0.0) roll = 6.283 * spin;
    float size_m = (0.11 + 0.19 * spin) * (1.0 - smoothstep(0.83, 1.0, age / max(0.01, COLOR.g * particle_lifetime_s)));
    vec2 quad = VERTEX.xy * vec2(mix(1.65, 2.6, kelp), mix(1.0, 0.48, kelp));
    quad.y *= mix(0.74, 1.0, cos(roll * 0.8) * 0.5 + 0.5);
    vec2 patch = mat2(vec2(cos(roll), sin(roll)), vec2(-sin(roll), cos(roll))) * quad * size_m;
    VERTEX = MODELVIEW_MATRIX[3].xyz + vec3(patch, 0.0);
    NORMAL = normalize(vec3(0.25 * sin(roll), 0.35 * cos(roll), 1.0));
}
void fragment() {
    vec2 q = UV * 2.0 - 1.0;
    float edge = length(q + vec2(0.06, 0.13) * sin(q.yx * 8.0 + spin * 9.0));
    float holes = sin(q.x * 17.0 + spin) * sin(q.y * 18.0 - q.x * 7.0);
    if (edge > 0.88 || (kelp < 0.5 && holes > 0.74 && edge > 0.39)) discard;
    ALBEDO = mix(mix(vec3(0.54, 0.65, 0.63), vec3(0.90, 0.93, 0.88), 0.55 + 0.40 * holes),
                 mix(vec3(0.085, 0.091, 0.026), vec3(0.22, 0.19, 0.06), spin), kelp);
    ROUGHNESS = mix(0.58, 0.31, kelp);
    SPECULAR = 0.35;
}
