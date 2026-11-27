const vec2 SMALL_WING_SIZE_M = vec2(4.5, 4.7);
const vec2 LARGE_WING_SIZE_M = vec2(23.0, 9.5);
const float SURGE_GRAVITY_MPS2 = 9.81;
const float BURST_LAST_FRAME = 8.0;
const float SURGE_LAST_FRAME = 15.0;
const float BURST_END_LIFE = (0.35 - 0.045) / 2.25;
const vec2 WING_DRIVE_M = vec2(0.30, 1.20);
const vec2 WING_TURNOVER_M = vec2(0.24, 0.95);
const float WING_BOW_M = 0.48;
const float WING_BASE_M = 0.28;

// Peak frame and height relative to the nominal wing size in surge_body.png.
const vec2 SURGE_PEAKS[8] = {
    vec2(11.0, 0.961), vec2(12.0, 0.902), vec2(11.0, 0.765), vec2(11.0, 0.809),
    vec2(10.0, 0.603), vec2(11.0, 0.858), vec2(10.0, 0.388), vec2(10.0, 0.260)
};

int surge_variant_for(int part, int form, float seed) {
    if (part == SURGE_FLANK) return form == SURGE_REEF && seed < 0.62 ? 5 : (seed > 0.77 ? 4 : 3);
    if (form == SURGE_SPILL) return seed > 0.42 ? 7 : 6;
    if (form == SURGE_SLANT) return seed < 0.74 ? 4 : 1;
    if (form == SURGE_REEF) return seed < 0.80 ? 5 : 4;
    if (form == SURGE_FAN) return seed < 0.76 ? 2 : 4;
    return seed < 0.54 ? 0 : 1;
}

vec2 surge_bake_size(int form, float scale, float seed) {
    vec2 aspect = vec2(1.0);
    if (form == SURGE_FAN) aspect = vec2(1.23, 0.72);
    if (form == SURGE_SLANT) aspect = vec2(1.03, 0.76);
    if (form == SURGE_REEF) aspect = vec2(0.91, 0.84);
    if (form == SURGE_SPILL) aspect = vec2(1.18, 0.48);
    return mix(SMALL_WING_SIZE_M, LARGE_WING_SIZE_M, scale) * aspect *
        vec2(mix(0.79, 1.17, fract(seed * 5.37)), mix(0.85, 1.12, seed));
}

float surge_frame_life(float frame) {
    if (frame <= BURST_LAST_FRAME) return frame * (BURST_END_LIFE / BURST_LAST_FRAME);
    float tail = (frame - BURST_LAST_FRAME) / (SURGE_LAST_FRAME - BURST_LAST_FRAME);
    return mix(BURST_END_LIFE, 1.0, tail * (1.0 + tail) * 0.5);
}

vec2 surge_apex(int variant) {
    vec2 peak = SURGE_PEAKS[variant];
    return vec2(surge_frame_life(peak.x), peak.y);
}

float surge_pose_life(float progress, float apex) {
    const float ROUND_APEX_FROM = 0.76;
    float start = ROUND_APEX_FROM * apex;
    float approach = clamp((progress - start) / (apex - start), 0.0, 1.0);
    // Match the ascent rate, then bring the baked mesh to rest before gravity takes over.
    return min(progress, start) + (apex - start) * (approach + approach * approach * (1.0 - approach));
}

float surge_fall_seconds(float age, float progress, float apex) {
    return age * max(0.0, 1.0 - apex / max(progress, 0.0001));
}

float surge_drop_m(float falling) {
    return 0.5 * SURGE_GRAVITY_MPS2 * falling * falling;
}

float surge_drift_m(float falling, float scale) {
    return mix(0.28, 1.30, scale) * falling * falling / (0.36 + falling);
}

float wing_fall(float progress) { return smoothstep(0.29, 0.86, progress); }

float wing_turnover(float falling, float scale) {
    return mix(WING_TURNOVER_M.x, WING_TURNOVER_M.y, scale) * mix(0.33, 1.0, falling);
}

float surge_curl_m(float crown, float pose, float scale) {
    return WING_BASE_M + crown * mix(WING_DRIVE_M.x, WING_DRIVE_M.y, scale) +
        crown * crown * wing_turnover(wing_fall(pose), scale);
}
