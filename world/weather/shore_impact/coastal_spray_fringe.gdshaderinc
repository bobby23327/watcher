const vec2 FRINGE_TRAVEL_M = vec2(0.55, 3.8);
const vec2 FRINGE_HEIGHT_M = vec2(0.075, 2.35);

vec2 fringe_tangent(vec2 outward) {
    return vec2(outward.y, -outward.x);
}

float fringe_travel(int panel, float local_seed, float power, float incoming_along) {
    float side = panel == 1 ? -1.0 : 1.0;
    if (panel == 3) side = abs(incoming_along) > 0.18 ? sign(incoming_along) : (local_seed < 0.5 ? -1.0 : 1.0);
    float reach = mix(FRINGE_TRAVEL_M.x, FRINGE_TRAVEL_M.y, power) * mix(0.79, 1.0, local_seed);
    if (panel == 3) reach *= 0.36;
    return side * reach * (0.90 + 0.10 * side * clamp(incoming_along, -1.0, 1.0));
}

// Keep the launch at the instantaneous free surface. A spent tongue separates only by a fraction of a metre.
float fringe_foot_height(float water, float launch) {
    return water + smoothstep(0.47, 0.95, life) * clamp(launch - water, -0.18, 0.34);
}

vec4 fringe_nozzle(vec3 base, vec2 normal, float side, float local_seed, float water) {
    base.xz += fringe_tangent(normal) * sign(side) * mix(0.10, 0.25, local_seed) + normal * (0.05 + 0.07 * local_seed);
    base.y = fringe_foot_height(water, base.y);
    return vec4((inverse(coast_from_world) * vec4(base, 1.0)).xyz, 1.0);
}

// Follow the same face in short tangent steps; a gap or a reversal of its normal terminates the wing.
float fringe_follow(inout vec2 p, inout vec2 normal, float height, float travel, float clearance) {
    vec2 probe = p + fringe_tangent(normal) * travel;
    vec3 section = rock_section(probe, height);
    float gradient = length(section.yz);
    vec2 next_normal = section.yz / max(gradient, 0.001);
    float correction = clearance - section.x;
    float confidence = smoothstep(0.22, 0.65, gradient) * smoothstep(0.08, 0.78, dot(next_normal, normal));
    confidence *= 1.0 - smoothstep(0.45, 1.05, abs(correction));
    p = probe + next_normal * clamp(correction, -1.05, 1.05);
    normal = next_normal;
    return confidence;
}

vec4 fringe_contact(vec3 origin, vec3 outward, int panel, float local_seed, float height_m, float incoming_along) {
    vec3 base = (coast_from_world * vec4(origin, 1.0)).xyz;
    vec2 normal = (mat3(coast_from_world) * outward).xz;
    normal /= max(length(normal), 0.001);
    float power = smoothstep(FRINGE_HEIGHT_M.x, FRINGE_HEIGHT_M.y, height_m);
    float travel = fringe_travel(panel, local_seed, power, incoming_along);
    if (!use_spray_history) return fringe_nozzle(base, normal, travel, local_seed, base.y);
    float source_water = spray_water_height(base.xz);
    vec3 wet = vec3(base.x, source_water, base.z);
    vec3 section = rock_section(wet.xz, wet.y);
    float source_weight = rock_section_weight(wet);
    if (source_weight <= 0.0 || abs(section.x) >= ROCK_DISTANCE_BAND_M - 0.06 || length(section.yz) < 0.22)
        return fringe_nozzle(base, normal, travel, local_seed, source_water);
    vec2 face = normalize(section.yz);
    float confidence = source_weight * smoothstep(0.08, 0.72, dot(face, normal));
    float clearance = mix(0.15, 0.42, local_seed) + (panel == 3 ? 0.12 : 0.0);
    vec2 foot = wet.xz + face * (clearance - section.x);
    float step_m = travel / 3.0;
    for (int i = 0; i < 3; i++) {
        confidence *= fringe_follow(foot, face, source_water, step_m, clearance);
        if (confidence < 0.002) return vec4(origin, 0.0);
    }
    float water = spray_water_height(foot);
    confidence *= fringe_follow(foot, face, water, 0.0, clearance);
    confidence *= rock_section_weight(vec3(foot.x, water, foot.y));
    float drop = max(source_water, base.y) - water;
    confidence *= 1.0 - smoothstep(0.42 + 0.20 * power, 1.28 + 0.52 * power, drop);
    wet = vec3(foot.x, fringe_foot_height(water, base.y), foot.y);
    return vec4((inverse(coast_from_world) * vec4(wet, 1.0)).xyz, confidence);
}
