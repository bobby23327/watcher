float rf_smooth(float low, float high, float value) {
    float t = clamp((value - low) / (high - low), 0.0, 1.0);
    return t * t * (3.0 - 2.0 * t);
}

float rf_shower_base() {
    return 1200.0;
}

float rf_shower_edge() {
    return 1650.0;
}

float rf_fall_height(float height) {
    return max(0.0, height);
}

float rf_shower(float east, float south, float height, float tilt_east, float tilt_south, float peak) {
    if (height >= rf_shower_base()) return 0.0;
    float fall = rf_shower_base() - rf_fall_height(height);
    float x = east - tilt_east * fall;
    float z = south - tilt_south * fall;
    float radius_squared = x * x + z * z;
    if (radius_squared >= rf_shower_edge() * rf_shower_edge()) return 0.0;
    return peak * (1.0 - rf_smooth(500.0, rf_shower_edge(), sqrt(radius_squared)));
}

float rf_hp_top() {
    return 4600.0;
}

float rf_hp_drop(float height) {
    return rf_fall_height(height) - 1400.0;
}

float rf_axis(float east, float south, float axis_east, float axis_south) {
    return east * axis_east + south * axis_south;
}

float rf_hp_along(float east, float south, float axis_east, float axis_south, float tilt_east, float tilt_south, float drop) {
    return rf_axis(east, south, axis_east, axis_south) + (rf_axis(tilt_east, tilt_south, axis_east, axis_south) + 0.55) * drop;
}

float rf_hp_cross(float east, float south, float axis_east, float axis_south, float tilt_east, float tilt_south, float drop) {
    return rf_axis(east, south, -axis_south, axis_east) + (rf_axis(tilt_east, tilt_south, -axis_south, axis_east) - 0.16) * drop;
}

float rf_hp_lobe(float east, float south, float centre_east, float centre_south, float radius_east, float radius_south) {
    float x = (east - centre_east) / radius_east;
    float z = (south - centre_south) / radius_south;
    return 1.0 - rf_smooth(0.22, 1.0, x * x + z * z);
}

float rf_hp_rate(float height, float coverage, float peak) {
    return peak * coverage * (1.0 - rf_smooth(3000.0, rf_hp_top(), height));
}

float rf_wall_bend_reach() {
    return 440.0;
}

float rf_wall_rain_start() {
    return -50.0;
}

float rf_wall_full_strength_depth() {
    return 500.0;
}

float rf_wall_rain_envelope(float depth) {
    return rf_smooth(rf_wall_rain_start(), rf_wall_full_strength_depth(), depth);
}

float rf_wall_depth(float flat_depth, float along_km, float broad_phase, float fine_phase) {
    float broad = 320.0 * sin(along_km * 0.69 + broad_phase);
    float fine = 120.0 * sin(along_km * 2.05 + fine_phase);
    return flat_depth + broad + fine;
}

float rf_wall_rate(float flat_depth, float normal, float along_km, float strength, float broad_phase, float fine_phase, float slow_phase, float gust_phase) {
    if (strength <= 0.0 || flat_depth + rf_wall_bend_reach() <= rf_wall_rain_start()) return 0.0;
    float depth = rf_wall_depth(flat_depth, along_km, broad_phase, fine_phase);
    if (depth <= rf_wall_rain_start()) return 0.0;
    float slow = sin(along_km * 1.8 + slow_phase);
    float gust = sin(normal * 0.01 + along_km * 1.45 + gust_phase + 0.65 * slow);
    float band = 0.5 + 0.5 * (0.77 * gust + 0.23 * slow);
    return strength * rf_wall_rain_envelope(depth) * (22.0 + 48.0 * band);
}

float rf_influence_weight(float distance_squared, float radius, float feather, float strength) {
    if (radius == 0.0) return strength;
    if (distance_squared >= radius * radius) return 0.0;
    float core = radius - feather;
    if (distance_squared <= core * core) return strength;
    return strength * (1.0 - rf_smooth(core, radius, sqrt(distance_squared)));
}

float rf_apply_influence(float current, float target, float weight, bool at_least) {
    return at_least ? max(current, target * weight) : current + (target - current) * weight;
}

float rf_optical_top() {
    return 4600.0;
}

float rf_extinction(float rate, float height) {
    return 0.000045 * rate * (1.0 - rf_smooth(1100.0, rf_optical_top(), height));
}

float rf_whiteout_extinction(float rate, float distance_squared, float envelope) {
    if (rate <= 0.0 || envelope <= 0.0) return 0.0;
    return 0.036 * envelope * (1.0 - rf_smooth(625.0, 3600.0, distance_squared));
}

float rf_handoff_start() {
    return 70.0;
}

float rf_handoff_end() {
    return 110.0;
}

float rf_handoff(float distance_m) {
    return rf_smooth(rf_handoff_start(), rf_handoff_end(), distance_m);
}
