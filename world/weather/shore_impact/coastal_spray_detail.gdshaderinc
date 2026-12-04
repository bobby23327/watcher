uniform sampler2D spray_filaments : repeat_enable, filter_linear_mipmap;
uniform bool use_advected_spray_filaments = true;

const vec2 FILAMENT_TILES_PER_M = vec2(1.54, 0.44);
const vec2 FOAM_BEAD_TILES_PER_M = vec2(4.1, 2.8);
const vec2 FOAM_BEAD_FOOTPRINT_M = vec2(0.009, 0.039);
const vec2 FILAMENT_NEAR_RANGE_M = vec2(12.0, 26.0);
const vec2 FILAMENT_PIXEL_WIDTH_M = vec2(0.018, 0.072);
const vec2 FILAMENT_ROOT_MARGIN_UV = vec2(0.045, 0.17);
const vec2 FILAMENT_FRINGE_DENSITY = vec2(0.14, 0.72);
const vec2 FILAMENT_FALL_PHASE = vec2(0.52, 0.94);
const vec2 JET_TRAVEL_PER_FRAME_M = vec2(0.08, 0.38);
const vec2 FILAMENT_THRESHOLD = vec2(0.27, 0.69);
const vec2 FILAMENT_ANTIALIAS = vec2(0.035, 0.18);
const vec2 FILAMENT_COVERAGE_RANGE = vec2(0.24, 1.28);
const float FILAMENT_CYCLE_FRAMES = 3.0;
const float FILAMENT_SLOPE_GAIN = 0.74;
const vec4 FILAMENT_TEXTURE_CENTER = vec4(0.34, 0.17, 0.5, 0.5);
const vec2 WET_CORE_DENSITY = vec2(0.34, 0.86);
const vec3 WET_CORE_TINT = vec3(0.85, 0.94, 0.95);
const vec3 WET_CORE_TRANSMISSION = vec3(0.06, 0.30, 0.28);
const vec2 WET_GLINT_POWER = vec2(44.0, 124.0);
const vec2 WET_GLINT_REFLECTANCE = vec2(0.12, 0.78);

struct SprayDetail {
    float coverage;
    vec2 tilt;
    float wet_core;
};

vec4 advected_filaments(vec2 uv, vec2 flow, vec2 scale, mat2 gradient) {
    vec2 phase = fract(vec2(life * SURGE_FLOW_INTERVALS / FILAMENT_CYCLE_FRAMES) + vec2(0.0, 0.5));
    vec2 travel = flow * (scale * FILAMENT_CYCLE_FRAMES);
    vec2 domain = uv * scale + seed * vec2(0.81, 1.37);
    vec4 first = textureGrad(spray_filaments, domain - phase.x * travel, gradient[0], gradient[1]);
    vec4 second = textureGrad(spray_filaments, domain + vec2(0.37, 0.61) - phase.y * travel, gradient[0], gradient[1]);
    float blend = smoothstep(0.0, 1.0, 1.0 - abs(2.0 * phase.x - 1.0));
    vec2 weights = vec2(blend, 1.0 - blend);
    // Each phase can wrap while hidden. Unit variance keeps the liquid ridges sharp at the crossfade.
    return FILAMENT_TEXTURE_CENTER + ((first - FILAMENT_TEXTURE_CENTER) * weights.x + (second - FILAMENT_TEXTURE_CENTER) * weights.y)
        * inversesqrt(dot(weights, weights));
}

// Aerated ridges carry a second, centimetre-scale bead field; its contribution vanishes below pixel resolution.
float resolved_foam_grain(vec2 uv, vec2 flow, vec2 size_m, mat2 footprint_m) {
    float footprint = max(length(footprint_m[0]), length(footprint_m[1]));
    float gain = 1.0 - smoothstep(FOAM_BEAD_FOOTPRINT_M.x, FOAM_BEAD_FOOTPRINT_M.y, footprint);
    if (gain <= 0.0) return 0.0;
    mat2 gradient = mat2(footprint_m[0] * FOAM_BEAD_TILES_PER_M, footprint_m[1] * FOAM_BEAD_TILES_PER_M);
    vec4 bead = advected_filaments(uv + 0.37, flow, size_m * FOAM_BEAD_TILES_PER_M, gradient);
    return gain * (0.63 * (bead.r - FILAMENT_TEXTURE_CENTER.r) + 0.37 * (bead.g - FILAMENT_TEXTURE_CENTER.g));
}

SprayDetail spray_detail(vec2 uv, vec2 uv_dx, vec2 uv_dy, vec2 flow, vec2 size_m, float density, float distance_m) {
    SprayDetail detail = SprayDetail(1.0, vec2(0.0), 0.0);
    if (!use_advected_spray_filaments || density <= MIN_SPRAY_ALPHA) return detail;
    // Retain wet-water core specular and subsurface response smoothly beyond the filament resolution limit.
    float mid_wet = smoothstep(WET_CORE_DENSITY.x, WET_CORE_DENSITY.y, density)
        * (1.0 - smoothstep(32.0, 68.0, distance_m));
    if (distance_m >= FILAMENT_NEAR_RANGE_M.y) {
        detail.wet_core = 0.45 * mid_wet;
        return detail;
    }
    vec2 dx_m = uv_dx * size_m;
    vec2 dy_m = uv_dy * size_m;
    float footprint = max(length(dx_m), length(dy_m));
    float resolved = 1.0 - smoothstep(FILAMENT_PIXEL_WIDTH_M.x, FILAMENT_PIXEL_WIDTH_M.y, footprint);
    float near_weight = 1.0 - smoothstep(FILAMENT_NEAR_RANGE_M.x, FILAMENT_NEAR_RANGE_M.y, distance_m);
    float root_weight = smoothstep(FILAMENT_ROOT_MARGIN_UV.x, FILAMENT_ROOT_MARGIN_UV.y, ATLAS_WATERLINE_V - uv.y);
    float gain = resolved * near_weight * root_weight;
    if (gain <= 0.0) {
        detail.wet_core = 0.45 * mid_wet;
        return detail;
    }
    mat2 gradient = mat2(dx_m * FILAMENT_TILES_PER_M, dy_m * FILAMENT_TILES_PER_M);
    vec4 filament = advected_filaments(uv, flow, size_m * FILAMENT_TILES_PER_M, gradient);
    float fringe = 1.0 - smoothstep(FILAMENT_FRINGE_DENSITY.x, FILAMENT_FRINGE_DENSITY.y, density);
    float tear = max(fringe, 0.70 * smoothstep(FILAMENT_FALL_PHASE.x, FILAMENT_FALL_PHASE.y, life));
    if (lane == SPRAY_COLUMN) {
        // Fast ejected sheets stretch into ligaments while the slower water underneath stays connected.
        float travel_m = length(flow * size_m);
        tear = max(tear, 0.78 * smoothstep(JET_TRAVEL_PER_FRAME_M.x, JET_TRAVEL_PER_FRAME_M.y, travel_m));
    }
    float height = mix(filament.r, max(0.42 * filament.r, filament.g), 0.65 * tear);
    float threshold = mix(FILAMENT_THRESHOLD.x, FILAMENT_THRESHOLD.y, (1.0 - density) * tear);
    float aa = clamp(1.4 * length(vec2(footprint * 2.5, 0.035)), FILAMENT_ANTIALIAS.x, FILAMENT_ANTIALIAS.y);
    float thread = smoothstep(threshold - aa, threshold + aa, height);
    detail.coverage = mix(1.0, mix(FILAMENT_COVERAGE_RANGE.x, FILAMENT_COVERAGE_RANGE.y, thread), gain * tear);
    float grain = resolved_foam_grain(uv, flow, size_m, mat2(dx_m, dy_m));
    detail.coverage *= 1.0 + 0.82 * grain * gain;
    detail.wet_core = max(0.45 * mid_wet, gain * smoothstep(WET_CORE_DENSITY.x, WET_CORE_DENSITY.y, density));
    detail.tilt = (filament.ba - 0.5) * (FILAMENT_SLOPE_GAIN * gain * smoothstep(0.18, 0.84, density));
    return detail;
}

vec3 wet_spray_light(vec3 normal, vec3 view, vec3 light_direction, float wet_core, float transmission) {
    vec3 facing = dot(normal, view) < 0.0 ? -normal : normal;
    vec3 sum_direction = view + light_direction;
    vec3 halfway = sum_direction * inversesqrt(max(dot(sum_direction, sum_direction), 0.00001));
    float grazing = 1.0 - clamp(dot(facing, view), 0.0, 1.0);
    float reflectance = mix(WET_GLINT_REFLECTANCE.x, WET_GLINT_REFLECTANCE.y, pow(grazing, 5.0));
    float glint = pow(max(0.0, dot(facing, halfway)), mix(WET_GLINT_POWER.x, WET_GLINT_POWER.y, wet_core));
    glint *= reflectance * smoothstep(0.0, 0.13, dot(light_direction, facing));
    return wet_core * (vec3(glint) + WET_CORE_TRANSMISSION * transmission);
}
