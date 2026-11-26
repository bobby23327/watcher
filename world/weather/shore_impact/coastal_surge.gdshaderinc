const int SURGE_LEFT = 6;
const int SURGE_RIGHT = 7;
const int SURGE_APRON = 8;
const vec2 SURGE_ENERGY = vec2(0.52, 0.87);
const vec2 SURGE_SWELL_RMS_M = vec2(1.14, 1.68);
const vec2 SURGE_WING_LIFETIME_S = vec2(2.55, 4.05);
const vec2 SURGE_APRON_LIFETIME_S = vec2(2.30, 3.65);
const float SURGE_FIRST_WING_DELAY_S = 0.08;
const float SURGE_SECOND_WING_DELAY_S = 0.22;
const float SURGE_MAX_LIFETIME_S = SURGE_WING_LIFETIME_S.y + SURGE_SECOND_WING_DELAY_S;

float surge_weight(float energy, float swell_rms_m) {
    return smoothstep(SURGE_ENERGY.x, SURGE_ENERGY.y, energy)
        * smoothstep(SURGE_SWELL_RMS_M.x, SURGE_SWELL_RMS_M.y, swell_rms_m);
}

float surge_delay(int part) {
    if (part == SURGE_APRON) return 0.0;
    return part == SURGE_LEFT ? SURGE_FIRST_WING_DELAY_S : SURGE_SECOND_WING_DELAY_S;
}

float surge_duration(int part, float power) {
    vec2 seconds = part == SURGE_APRON ? SURGE_APRON_LIFETIME_S : SURGE_WING_LIFETIME_S;
    return mix(seconds.x, seconds.y, power);
}
