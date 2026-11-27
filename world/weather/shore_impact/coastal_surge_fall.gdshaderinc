const vec2 SMALL_WING_SIZE_M = vec2(1.6, 1.30);
const vec2 LARGE_WING_SIZE_M = vec2(13.0, 6.6);
const float SURGE_GRAVITY_MPS2 = 9.81;
const float BURST_LAST_FRAME = 12.0;
const float SURGE_LAST_FRAME = 47.0;
const float BAKED_DURATION_S = 2.25;
const float BAKED_HEIGHT_M = 5.8;
const float BURST_END_LIFE = (0.35 - 0.045) / BAKED_DURATION_S;
const vec2 WING_DRIVE_M = vec2(0.30, 1.20);
const vec2 WING_TURNOVER_M = vec2(0.24, 0.95);
const float WING_BOW_M = 0.48;
const float WING_BASE_M = 0.28;

// Peak frame and height relative to the nominal wing size in surge_body.png.
const vec2 SURGE_PEAKS[8] = {
    vec2(25.0, 0.971), vec2(31.0, 0.897), vec2(29.0, 0.765), vec2(28.0, 0.829),
    vec2(24.0, 0.589), vec2(26.0, 0.863), vec2(22.0, 0.407), vec2(22.0, 0.255)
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
    vec2 aspect = mix(vec2(0.66, 1.26), vec2(1.03, 0.92), seed);
    if (form == SURGE_FAN) aspect = vec2(1.26, 0.68);
    if (form == SURGE_SLANT) aspect = vec2(1.03, 0.76);
    if (form == SURGE_REEF) aspect = vec2(0.72, 1.10);
    if (form == SURGE_SPILL) aspect = vec2(1.21, 0.47);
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

float surge_fall_seconds(float age, float progress, float apex) {
    return age * max(0.0, 1.0 - apex / max(progress, 0.0001));
}

float surge_drop_m(float falling) {
    return 0.5 * SURGE_GRAVITY_MPS2 * falling * falling;
}

// The parcels already fall under gravity in the bake's own space and time.
float baked_drop_m(float elapsed_life, float height_m) {
    return surge_drop_m(BAKED_DURATION_S * max(0.0, elapsed_life)) * height_m / BAKED_HEIGHT_M;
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
