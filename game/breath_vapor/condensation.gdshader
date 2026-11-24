shader_type spatial;
render_mode cull_front, depth_draw_never, depth_test_disabled, specular_disabled;

uniform sampler3D mixture : filter_linear, repeat_enable;
uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec3 sky_scatter;
// Age, extinction per metre and independent texture coordinates of the released parcel.
instance uniform vec4 exhale = vec4(0.0);
varying vec3 shell_exit;
varying flat vec3 local_eye;
const int SAMPLES = 12;

void vertex() {
    shell_exit = VERTEX;
    local_eye = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
}

float concentration(vec3 p) {
    float age = exhale.x;
    float angle = p.z * (1.45 + 1.8 * age) + 1.4 * age + exhale.z * 4.0;
    float s = sin(angle), c = cos(angle);
    vec2 fold = mat2(vec2(c, s), vec2(-s, c)) * p.xy;
    fold.x -= 0.10 + 0.22 * age;
    vec3 q = vec3(fold, p.z) * vec3(0.36, 0.37, 0.31);
    vec3 phase = vec3(exhale.z, exhale.w, exhale.z + exhale.w);
    float billow = texture(mixture, q + phase + vec3(0, 0, -0.14 * exhale.x)).r;
    float filament = texture(mixture, q * 2.6 - phase + vec3(0.12 * exhale.x, 0, 0)).r;
    float boundary = 1.0 - dot(p, p);
    float edge = boundary + (billow - 0.53) * (1.08 + 0.55 * age);
    float entrained = mix(billow, filament, 0.26 + 0.18 * age);
    float wisps = smoothstep(0.25 + 0.20 * age, 0.71, entrained);
    float core = (1.0 - age) * (1.0 - smoothstep(0.08, 0.54, length(fold)));
    float density = mix(wisps, 0.58 + 0.42 * filament, core);
    return smoothstep(0.0, 0.42, boundary) * smoothstep(0.08, 0.71, edge) * density;
}

void fragment() {
    float ray_length = length(shell_exit - local_eye);
    vec3 ray = (shell_exit - local_eye) / ray_length;
    float middle = -dot(local_eye, ray);
    float chord_sq = 1.0 - dot(local_eye + ray * middle, local_eye + ray * middle);
    if (chord_sq <= 0.0) discard;
    float chord = sqrt(chord_sq);
    vec2 ndc = SCREEN_UV * 2.0 - 1.0;
    vec4 near_h = INV_PROJECTION_MATRIX * vec4(ndc, 1.0, 1.0);
    float enter = max(middle - chord, ray_length * (near_h.z / near_h.w) / VERTEX.z);
    float leave = middle + chord;
    float opaque = texture(scene_depth, SCREEN_UV).r;
    if (opaque > 0.0) {
        vec4 hit = INV_PROJECTION_MATRIX * vec4(ndc, opaque, 1.0);
        leave = min(leave, ray_length * (hit.z / hit.w) / VERTEX.z);
    }
    if (leave <= enter) discard;
    float step_length = (leave - enter) / float(SAMPLES);
    vec3 p = local_eye + ray * (enter + 0.5 * step_length);
    float integrated = 0.0;
    for (int i = 0; i < SAMPLES; i++) {
        integrated += concentration(p);
        p += ray * step_length;
    }
    float metres_per_unit = length(VERTEX) / ray_length;
    ALPHA = 1.0 - exp(-integrated * step_length * metres_per_unit * exhale.y);
    if (ALPHA < 0.001) discard;
    ALBEDO = vec3(0.83, 0.90, 0.96);
    // Droplets scatter diffuse light from an entire hemisphere, even with the sun behind the tower.
    EMISSION = ALBEDO * sky_scatter;
    ROUGHNESS = 1.0;
    NORMAL = normalize((VIEW_MATRIX * vec4(0, 1, 0, 0)).xyz);
}

void light() {
    float forward_scatter = pow(max(dot(-VIEW, LIGHT), 0.0), 3.0);
    DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (0.68 + 0.92 * forward_scatter) / PI;
}
