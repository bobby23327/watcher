const float ROCK_DEFLECTION_M = 1.25;
const float FULL_CONTACT_HEIGHT_M = 7.0;
const vec2 WING_SCALLOP_M = vec2(0.07, 0.48);
const vec2 WING_SIDE_SPREAD_M = vec2(0.22, 0.75);
const float UPPER_WING_WIDTH = 0.64;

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

int surge_variant() { return surge_variant_for(lane, form, seed); }

vec2 surge_dimensions() {
    vec2 size = surge_bake_size(form, throw_scale, seed);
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

vec2 wing_slopes(vec2 uv) {
    float across = 2.0 * uv.x - 1.0;
    float crown = surge_crown(uv.y);
    float bow = WING_BOW_M * (1.0 - across * across);
    float lateral = -4.0 * WING_BOW_M * across * crown;
    float vertical = mix(WING_DRIVE_M.x, WING_DRIVE_M.y, throw_scale) +
        2.0 * crown * wing_turnover(wing_fall(life), throw_scale) + bow;
    return vec2(lateral, vertical / SURGE_ATLAS_COVERAGE) / surge_dimensions();
}

vec3 surge_wing(vec2 plane, float across, float crown, vec3 outward, vec3 wind, float age, float progress) {
    float falling = wing_fall(progress);
    vec3 tangent = cross(WORLD_UP, outward);
    float bow = max(0.0, 1.0 - across * across);
    float scallop = surge_fold(across, crown, progress);
    float curl = surge_curl_m(crown, progress, throw_scale);
    curl += crown * (WING_BOW_M * bow + scallop * mix(WING_SCALLOP_M.x, WING_SCALLOP_M.y, throw_scale));
    float spread = 0.20 + crown * mix(WING_SIDE_SPREAD_M.x, WING_SIDE_SPREAD_M.y, throw_scale);
    if (form == SURGE_SLANT || form == SURGE_REEF) spread *= 1.36;
    float height = plane.y * (1.0 - 0.12 * crown * falling) + scallop * crown * throw_scale * 0.65;
    vec3 wind_drift = seaward_wind(wind, outward) * (0.018 * age * age * crown);
    return tangent * (plane.x + surge_side() * spread) + WORLD_UP * height + outward * curl + wind_drift;
}

vec2 surge_plane(vec2 uv, vec2 dimensions) {
    vec2 plane = vec2(uv.x - 0.5, ATLAS_WATERLINE_V - uv.y) * dimensions;
    plane.x *= mix(1.0, UPPER_WING_WIDTH, smoothstep(0.10, 0.72, surge_crown(uv.y)));
    return plane;
}

vec3 surge_offset(vec2 uv, vec3 outward, vec3 wind, float age, float progress) {
    vec2 dimensions = surge_dimensions();
    vec2 plane = surge_plane(uv, dimensions);
    float crown = surge_crown(uv.y);
    float across = clamp(uv.x * 2.0 - 1.0, -1.0, 1.0);
    float apex = surge_apex(surge_variant()).x;
    float falling = surge_fall_seconds(age, progress, apex);
    vec3 wing = surge_wing(plane, across, crown, outward, wind, age, progress);
    float extra_drop = max(0.0, surge_drop_m(falling) - baked_drop_m(progress - apex, dimensions.y * SURGE_ATLAS_COVERAGE));
    return wing - WORLD_UP * extra_drop + outward * surge_drift_m(falling, throw_scale);
}
