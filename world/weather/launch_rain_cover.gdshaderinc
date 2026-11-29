uniform bool launch_cover_enabled = false;
uniform mat4 launch_cover_from_world;
uniform mat4 launch_glass_from_hull;
uniform vec2 launch_glass_half_size;
uniform vec4 launch_roof; // Roof height, forward and aft stations, and maximum half-beam.

const float LAUNCH_COVER_EDGE_M = 0.035;
const float LAUNCH_COCKPIT_SOLE_M = 0.40;

float launch_roof_half_beam(float z) {
    // Hardtop stations follow fitWheelhouse's roof rows.
    if (z < -1.18) return mix(0.88, 1.07, (z + 1.28) / 0.10);
    if (z < -0.89) return mix(1.07, 1.16, (z + 1.18) / 0.29);
    if (z < -0.58) return mix(1.16, 1.20, (z + 0.89) / 0.31);
    if (z < 0.68) return mix(1.20, 1.215, (z + 0.58) / 1.26);
    if (z < 1.15) return mix(1.215, 1.185, (z - 0.68) / 0.47);
    return mix(1.185, 1.08, (z - 1.15) / 0.12);
}

float launch_roof_cover(vec3 p, vec3 upstream) {
    if (upstream.y <= 0.0001) return 0.0;
    float height = launch_roof.x - p.y;
    vec2 hit = p.xz + upstream.xz * (height / upstream.y);
    float across = launch_roof_half_beam(clamp(hit.y, launch_roof.y, launch_roof.z)) - abs(hit.x);
    float along = min(hit.y - launch_roof.y, launch_roof.z - hit.y);
    return smoothstep(0.0, LAUNCH_COVER_EDGE_M, min(height, min(across, along)));
}

float launch_glass_cover(vec3 p, vec3 upstream) {
    vec3 glass_point = (launch_glass_from_hull * vec4(p, 1.0)).xyz;
    vec3 glass_ray = mat3(launch_glass_from_hull) * upstream;
    if (glass_point.z <= 0.0 || glass_ray.z >= -0.0001) return 0.0;
    vec2 hit = glass_point.xy - glass_ray.xy * (glass_point.z / glass_ray.z);
    vec2 margin = launch_glass_half_size - abs(hit);
    return smoothstep(0.0, LAUNCH_COVER_EDGE_M, min(glass_point.z, min(margin.x, margin.y)));
}

float launch_rain_exposure(vec3 world, vec3 upstream) {
    if (!launch_cover_enabled) return 1.0;
    vec3 p = (launch_cover_from_world * vec4(world, 1.0)).xyz;
    if (p.y < LAUNCH_COCKPIT_SOLE_M || p.y >= launch_roof.x || p.z <= launch_roof.y
        || p.z >= launch_roof.z || abs(p.x) >= launch_roof.w) return 1.0;
    vec3 local_upstream = mat3(launch_cover_from_world) * upstream;
    float roof = launch_roof_cover(p, local_upstream);
    if (roof >= 1.0) return 0.0;
    return 1.0 - max(roof, launch_glass_cover(p, local_upstream));
}
