const int MIST_RAY_STEPS = 4;
const float MIST_DRAG = 1.9;
const float VEIL_DRAG = 0.83;
const float VEIL_MAX_DRIFT_M = 41.0;
const float MIST_PROXY_CORNER_UV = 0.20;
const float MIST_PROXY_CLIP_GAP_M = 0.0001;
const float MIST_UNOCCLUDED_RANGE_M = 1e6;
const vec2 MIST_BILLOW_HEIGHT_M = vec2(0.16, 0.55);
const vec2 MIST_SURFACE_FADE_M = vec2(0.015, 0.42);
const vec2 MIST_EXTINCTION_PER_M = vec2(0.36, 0.71);
const vec2 VEIL_EXTINCTION_PER_M = vec2(0.31, 0.54);

struct MistPose {
    vec3 center;
    vec3 radii;
    float loft;
};

bool mist_lane() { return lane == SPRAY_MIST || lane == SURGE_VEIL; }

MistPose impact_mist(vec3 origin, vec3 outward, vec3 wind, float age) {
    vec3 drift = flight(outward * (0.45 + strength), seaward_wind(wind, outward) * 0.44, MIST_DRAG, age);
    vec3 extent = vec3(1.25 + 3.75 * life, 0.50 + 1.20 * life, 0.68 + 2.10 * life);
    float roll = sin(PI * life) * (0.65 + 0.35 * cos(seed * TAU + life * TAU));
    float loft = mix(MIST_BILLOW_HEIGHT_M.x, MIST_BILLOW_HEIGHT_M.y, roll * strength);
    vec3 center = origin + drift;
    center.y += to_surface(center) + loft;
    return MistPose(center, extent * (0.5 * (0.65 + strength)), loft);
}

MistPose surge_mist(vec3 origin, vec3 outward, vec3 wind, float age) {
    vec3 tangent = cross(WORLD_UP, outward);
    vec3 launch = outward * mix(1.05, 3.75, throw_scale) + tangent * shore_slide * 2.1;
    vec3 drift = flight(launch, seaward_wind(wind, outward) * mix(0.18, 0.46, throw_scale), VEIL_DRAG, age);
    drift *= min(1.0, VEIL_MAX_DRIFT_M / max(length(drift), 0.01));
    float settling = smoothstep(0.08, 0.96, life);
    vec3 extent = mix(vec3(3.6, 1.4, 2.1), vec3(18.5, 8.8, 12.4), throw_scale) * mix(0.64, 1.40, life);
    extent.y *= mix(1.0, 0.54, settling);
    float loft = mix(0.24, 4.7, throw_scale) * (1.0 - settling);
    vec3 center = origin + drift;
    center.y += to_surface(center) + loft;
    return MistPose(center, extent * 0.5, loft);
}

vec3 ellipsoid_view_extent(mat3 view_from_mist, vec3 radii) {
    mat3 axes = transpose(view_from_mist * mat3(vec3(radii.x, 0, 0), vec3(0, radii.y, 0), vec3(0, 0, radii.z)));
    return vec3(length(axes[0]), length(axes[1]), length(axes[2]));
}

// Project the near and far view bounds so rays still cover the ellipsoid as it crosses the near clip.
vec3 mist_proxy(vec2 uv, vec3 center, vec3 extent, mat4 projection, float near_z) {
    float front = min(near_z - MIST_PROXY_CLIP_GAP_M, center.z + extent.z);
    float back = min(front, center.z - extent.z);
    vec2 low = center.xy - extent.xy;
    vec2 high = center.xy + extent.xy;
    if (projection[3].w == 0.0) {
        float shrink = front / back;
        low = min(low, low * shrink);
        high = max(high, high * shrink);
    }
    vec2 corner = clamp((uv - 0.5) / (2.0 * MIST_PROXY_CORNER_UV) + 0.5, vec2(0.0), vec2(1.0));
    return vec3(mix(low, high, corner), front);
}

vec4 position_mist(vec2 uv, vec3 center, vec3 radii, mat3 view_axes, mat4 projection, mat4 inv_projection,
        out vec3 view_point) {
    vec3 extent = ellipsoid_view_extent(view_axes, radii);
    float near_z = spray_unproject(vec2(0.5), 1.0, inv_projection).z;
    if (center.z - extent.z >= near_z) {
        view_point = center;
        return CULLED_SPRAY_POSITION;
    }
    view_point = mist_proxy(uv, center, extent, projection, near_z);
    return projection * vec4(view_point, 1.0);
}

float mist_density(vec3 point, vec3 world, float water_y) {
    float air = smoothstep(MIST_SURFACE_FADE_M.x, MIST_SURFACE_FADE_M.y, world.y - water_y);
    if (air <= 0.0) return 0.0;
    if (use_spray_history) {
        vec3 coast = (coast_from_world * vec4(world, 1.0)).xyz;
        air *= smoothstep(SHORE_SOFT_CONTACT_M.x, SHORE_SOFT_CONTACT_M.y, spray_land_gap(coast));
        if (air <= 0.0) return 0.0;
    }
    vec3 uv = point * vec3(0.31, 0.22, 0.31) + seed + vec3(-0.18, 0.13, 0.08) * life;
    vec2 billow = textureLod(spray_billows, uv, 0.0).rg;
    float cloud = smoothstep(0.25, 0.75, billow.r + 0.32 * (billow.g - 0.5));
    float edge = max(0.0, 1.0 - dot(point, point));
    return air * edge * edge * mix(0.12, 1.0, cloud);
}

float integrate_mist(SprayRay ray, float opaque_range, out float front) {
    mat3 axes = transpose(sheet_frame);
    vec3 origin = (axes * (ray.view_origin - spray_contact_or_mist_center.xyz)) / spray_uv_or_mist_radii;
    vec3 direction = (axes * ray.view_direction) / spray_uv_or_mist_radii;
    vec2 span = spray_sphere_span(origin, direction);
    span = vec2(max(0.0, span.x), min(opaque_range, span.y));
    front = span.y;
    if (span.y <= span.x) return 0.0;
    float step_m = (span.y - span.x) / float(MIST_RAY_STEPS);
    float optical_depth = 0.0;
    for (int i = 0; i < MIST_RAY_STEPS; i++) {
        float distance_m = span.x + (float(i) + 0.5) * step_m;
        float density = mist_density(origin + direction * distance_m, ray.origin + ray.direction * distance_m,
            spray_contact_or_mist_center.w);
        optical_depth += density;
        if (density > MIN_SPRAY_ALPHA) front = min(front, distance_m);
    }
    float extinction = lane == SURGE_VEIL ? mix(VEIL_EXTINCTION_PER_M.x, VEIL_EXTINCTION_PER_M.y, throw_scale)
        : mix(MIST_EXTINCTION_PER_M.x, MIST_EXTINCTION_PER_M.y, strength);
    return 1.0 - exp(-extinction * optical_depth * step_m);
}
