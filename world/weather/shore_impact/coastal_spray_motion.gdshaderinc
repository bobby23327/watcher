const float ROCK_DEFLECTION_M = 1.25;
const float FULL_CONTACT_HEIGHT_M = 7.0;
const vec2 WING_DRIVE_M = vec2(0.80, 5.10);
const vec2 WING_TURNOVER_M = vec2(0.65, 5.35);
const vec2 WING_SCALLOP_M = vec2(0.15, 1.30);
const float WING_BOW_M = 1.9;
const vec2 APRON_RUNOUT_M = vec2(3.3, 10.5);
const vec2 APRON_LIFT_M = vec2(0.23, 1.35);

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
    float favored = abs(shore_slide) > 0.22 ? sign(shore_slide) : (seed < 0.48 ? -1.0 : 1.0);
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
    if (lane == SURGE_APRON)
        return mix(SMALL_APRON_SIZE_M, LARGE_APRON_SIZE_M, throw_scale) * vec2(width_variation, 1.0) / SURGE_ATLAS_COVERAGE;
    vec2 size = mix(SMALL_WING_SIZE_M, LARGE_WING_SIZE_M, throw_scale) * surge_aspect();
    size *= vec2(width_variation, mix(0.85, 1.12, seed));
    if (lane == SURGE_FLANK) size *= mix(vec2(0.53, 0.39), vec2(0.94, 0.88), fract(seed * 2.9));
    return size / SURGE_ATLAS_COVERAGE;
}

float to_surface(vec3 world) {
    vec3 coast = (coast_from_world * vec4(world, 1.0)).xyz;
    return spray_water_height(coast.xz) - coast.y;
}

float surge_fold(float across, float crown) {
    float phase = seed * TAU + crown * 2.7 + life * 2.1;
    return 0.68 * sin(across * TAU + phase) + 0.32 * sin(across * 10.7 - phase);
}

float surge_crown(float v) { return max(ATLAS_WATERLINE_V - v, 0.0) / SURGE_ATLAS_COVERAGE; }

float wing_fall() { return smoothstep(0.29, 0.86, life); }

float wing_turnover(float falling) {
    return mix(WING_TURNOVER_M.x, WING_TURNOVER_M.y, throw_scale) * mix(0.33, 1.0, falling);
}

vec2 wing_slopes(vec2 uv) {
    float across = 2.0 * uv.x - 1.0;
    float crown = surge_crown(uv.y);
    float bow = WING_BOW_M * (1.0 - across * across);
    float lateral = -4.0 * WING_BOW_M * across * crown;
    float vertical = mix(WING_DRIVE_M.x, WING_DRIVE_M.y, throw_scale) + 2.0 * crown * wing_turnover(wing_fall()) + bow;
    return vec2(lateral, vertical / SURGE_ATLAS_COVERAGE) / surge_dimensions();
}

vec3 surge_apron(float across_m, float across, float crown, vec3 outward, vec3 origin) {
    float pour = smoothstep(0.27, 0.76, life);
    vec3 tangent = cross(WORLD_UP, outward);
    float fold = surge_fold(across, crown);
    float travel = 0.48 + pour * mix(2.0, 7.6, throw_scale);
    float reach = mix(APRON_RUNOUT_M.x, APRON_RUNOUT_M.y, throw_scale) * (0.57 + 0.43 * pour);
    vec3 runout = outward * (travel + crown * reach * (1.0 + 0.19 * fold - 0.22 * across * across));
    runout += tangent * (across_m * mix(0.72, 1.35, pour) + 2.0 * shore_slide * pour);
    float lift = APRON_LIFT_M.x + APRON_LIFT_M.y * crown * (0.68 + 0.32 * fold) * mix(1.0, 0.37, pour);
    return runout + WORLD_UP * (to_surface(origin + runout) + lift);
}

vec3 surge_wing(vec2 plane, float across, float crown, vec3 outward, vec3 wind, float age) {
    float falling = wing_fall();
    vec3 tangent = cross(WORLD_UP, outward);
    float bow = max(0.0, 1.0 - across * across);
    float scallop = surge_fold(across, crown);
    float curl = 0.45 + crown * mix(WING_DRIVE_M.x, WING_DRIVE_M.y, throw_scale);
    curl += crown * crown * wing_turnover(falling);
    curl += crown * (WING_BOW_M * bow + scallop * mix(WING_SCALLOP_M.x, WING_SCALLOP_M.y, throw_scale));
    float spread = 0.36 + crown * mix(0.78, 4.2, throw_scale) + falling * throw_scale;
    if (form == SURGE_SLANT || form == SURGE_REEF) spread *= 1.36;
    float height = plane.y * (1.0 - 0.12 * crown * falling) + scallop * crown * throw_scale * 0.65;
    vec3 wind_drift = seaward_wind(wind, outward) * (0.018 * age * age * crown);
    return tangent * (plane.x + surge_side() * spread) + WORLD_UP * height + outward * curl + wind_drift;
}

vec3 surge_offset(vec2 uv, vec3 outward, vec3 wind, float age, vec3 origin) {
    vec2 plane = vec2(uv.x - 0.5, ATLAS_WATERLINE_V - uv.y) * surge_dimensions();
    float crown = surge_crown(uv.y);
    float across = clamp(uv.x * 2.0 - 1.0, -1.0, 1.0);
    if (lane == SURGE_APRON) return surge_apron(plane.x, across, crown, outward, origin);
    return surge_wing(plane, across, crown, outward, wind, age);
}
