const float ROCK_DEFLECTION_M = 1.25;
const float FULL_CONTACT_HEIGHT_M = 7.0;
const vec2 WING_DRIVE_M = vec2(0.80, 5.10);
const vec2 WING_TURNOVER_M = vec2(0.65, 5.35);
const vec2 WING_SCALLOP_M = vec2(0.15, 1.30);
const float WING_BOW_M = 1.9;

vec3 keep_surge_off_rock(vec3 coast) {
    if (rock_chart.z <= 0.0) return coast;
    vec3 section = rock_section(coast.xz, coast.y);
    float shallows = smoothstep(-ROCK_DEFLECTION_M, -0.45, section.x);
    float push = max(0.0, SHORE_SOFT_CONTACT_M.y - section.x) * shallows;
    coast.xz += section.yz * (min(push, ROCK_DEFLECTION_M) * rock_section_weight(coast));
    return coast;
}

vec3 seaward_wind(vec3 wind, vec3 outward) {
    return wind - outward * min(0.0, dot(wind, outward));
}

float surge_side() {
    float favored = abs(shore_alignment.x) > 0.22 ? sign(shore_alignment.x) : (seed < 0.48 ? -1.0 : 1.0);
    return lane == SURGE_FLANK ? -favored : favored;
}

vec2 surge_aspect() {
    if (form == SURGE_FAN) return vec2(1.23, 0.72);
    if (form == SURGE_SLANT) return vec2(1.03, 0.76);
    if (form == SURGE_REEF) return vec2(0.91, 0.84);
    if (form == SURGE_SPILL) return vec2(1.18, 0.48);
    return vec2(1.0);
}

vec2 surge_dimensions() {
    float width_variation = mix(0.79, 1.17, fract(seed * 5.37));
    vec2 size = mix(SMALL_WING_SIZE_M, LARGE_WING_SIZE_M, throw_scale) * surge_aspect();
    size *= vec2(width_variation, mix(0.85, 1.12, seed));
    size.x *= 1.0 + shore_alignment.y * (lane == SURGE_FLANK ? 0.18 : 0.08);
    if (lane == SURGE_FLANK) size *= mix(vec2(0.53, 0.39), vec2(0.94, 0.88), fract(seed * 2.9));
    return size / SURGE_ATLAS_COVERAGE;
}

float to_surface(vec3 world) {
    vec3 coast = (coast_from_world * vec4(world, 1.0)).xyz;
    return spray_water_height(coast.xz) - coast.y;
}

float surge_fold(float across, float crown, float progress) {
    float phase = seed * TAU + crown * 2.7 + progress * 2.1;
    return 0.68 * sin(across * TAU + phase) + 0.32 * sin(across * 10.7 - phase);
}

float surge_crown(float v) { return max(ATLAS_WATERLINE_V - v, 0.0) / SURGE_ATLAS_COVERAGE; }

float wing_fall(float progress) { return smoothstep(0.29, 0.86, progress); }

float wing_turnover(float falling) {
    return mix(WING_TURNOVER_M.x, WING_TURNOVER_M.y, throw_scale) * mix(0.33, 1.0, falling);
}

vec2 wing_slopes(vec2 uv) {
    float across = 2.0 * uv.x - 1.0;
    float crown = surge_crown(uv.y);
    float bow = WING_BOW_M * (1.0 - across * across);
    float lateral = -4.0 * WING_BOW_M * across * crown;
    float vertical = mix(WING_DRIVE_M.x, WING_DRIVE_M.y, throw_scale) + 2.0 * crown * wing_turnover(wing_fall(life)) + bow;
    return vec2(lateral, vertical / SURGE_ATLAS_COVERAGE) / surge_dimensions();
}

vec3 surge_wing(vec2 plane, float across, float crown, vec3 outward, vec3 wind, float age, float progress) {
    float falling = wing_fall(progress);
    vec3 tangent = cross(WORLD_UP, outward);
    float bow = max(0.0, 1.0 - across * across);
    float scallop = surge_fold(across, crown, progress);
    float curl = 0.45 + crown * mix(WING_DRIVE_M.x, WING_DRIVE_M.y, throw_scale);
    curl += crown * crown * wing_turnover(falling);
    curl += crown * (WING_BOW_M * bow + scallop * mix(WING_SCALLOP_M.x, WING_SCALLOP_M.y, throw_scale));
    float spread = 0.36 + crown * mix(0.78, 4.2, throw_scale) + falling * throw_scale;
    if (form == SURGE_SLANT || form == SURGE_REEF) spread *= 1.36;
    float height = plane.y * (1.0 - 0.12 * crown * falling) + scallop * crown * throw_scale * 0.65;
    vec3 wind_drift = seaward_wind(wind, outward) * (0.018 * age * age * crown);
    return tangent * (plane.x + surge_side() * spread) + WORLD_UP * height + outward * curl + wind_drift;
}

vec3 surge_offset(vec2 uv, vec3 outward, vec3 wind, float age, float progress) {
    vec2 plane = vec2(uv.x - 0.5, ATLAS_WATERLINE_V - uv.y) * surge_dimensions();
    float crown = surge_crown(uv.y);
    float across = clamp(uv.x * 2.0 - 1.0, -1.0, 1.0);
    return surge_wing(plane, across, crown, outward, wind, age, progress);
}
