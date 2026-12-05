uniform bool use_spray_mist_scattering = true;
uniform vec3 spray_mist_light_direction = vec3(0.0);
uniform sampler2D mist_blue_noise : repeat_disable, filter_nearest;

const int MIST_NEAR_STEPS = 8;
const int MIST_FAR_STEPS = 4;
const int NOISE_SLICE_SIDE = 32;
const int NOISE_TILE_COLUMNS = 8;
const float MIST_NOISE_HZ = 24.0;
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
const vec2 MIST_LIGHT_RANGE_M = vec2(34.0, 72.0);
const vec2 MIST_LIGHT_PROBE_FRACTIONS = vec2(0.22, 0.68);
const float MIST_KEY_DIRECTION_MATCH = 0.9998;
const vec2 MIST_PHASE_LOBES = vec2(0.72, -0.22);
const float MIST_FORWARD_WEIGHT = 0.67;
const float MIST_FORWARD_PEAK_LIMIT = 3.25;
const float MIST_SECOND_SCATTER_WEIGHT = 0.55;
const float MIST_SECOND_SCATTER_WIDTH = 0.5;
const vec2 MIST_SKY_HEIGHT_BLEND = vec2(-0.72, 0.66);
const vec2 MIST_SKY_FILL = vec2(0.67, 1.10);
const vec2 MIST_SKY_SHADOW = vec2(0.86, 1.02);

struct MistPose {
    vec3 center;
    vec3 radii;
    float water_y;
};

struct MistLighting {
    float direct;
    float weight;
    float sky;
};

struct MistTrace {
    float opacity;
    float front_m;
    MistLighting light;
};

bool mist_lane() { return lane == SPRAY_MIST || lane == SURGE_VEIL; }

MistPose impact_mist(vec3 origin, vec3 outward, vec3 wind, float age) {
    vec3 drift = flight(outward * (0.45 + strength), seaward_wind(wind, outward) * 0.44, MIST_DRAG, age);
    vec3 extent = vec3(1.25 + 3.75 * life, 0.50 + 1.20 * life, 0.68 + 2.10 * life);
    float roll = sin(PI * life) * (0.65 + 0.35 * cos(seed * TAU));
    float loft = mix(MIST_BILLOW_HEIGHT_M.x, MIST_BILLOW_HEIGHT_M.y, roll * strength);
    vec3 center = origin + drift + WORLD_UP * loft;
    // Water passing beneath the airborne mist clips its base. Its flight stays in the launch frame.
    return MistPose(center, extent * (0.5 * (0.65 + strength)), center.y + to_surface(center));
}

MistPose landing_mist(vec3 origin, vec3 outward, vec3 wind, float age) {
    vec3 launch = outward * mix(0.65, 1.36, throw_scale);
    vec3 drift = flight(launch, seaward_wind(wind, outward) * mix(0.18, 0.36, throw_scale), VEIL_DRAG, age);
    drift *= min(1.0, VEIL_MAX_DRIFT_M / max(length(drift), 0.01));
    float loft = landing_mist_loft(throw_scale, life);
    vec3 center = origin + drift + WORLD_UP * loft;
    return MistPose(center, landing_mist_radii(throw_scale, life), center.y + to_surface(center));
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

float mist_air(float height_m) { return smoothstep(MIST_SURFACE_FADE_M.x, MIST_SURFACE_FADE_M.y, height_m); }

float mist_body_density(vec3 point) {
    vec3 uv = point * vec3(0.31, 0.22, 0.31) + seed + vec3(-0.18, 0.13, 0.08) * life;
    vec2 billow = textureLod(spray_billows, uv, 0.0).rg;
    // Warp within the ray proxy so an outward curl cannot get cut by its analytic boundary.
    float boundary = max(0.0, 1.0 - dot(point, point));
    vec3 curl = vec3(billow.g - 0.5, billow.r - 0.5, 0.38 * point.y);
    vec3 warped = point - boundary * curl * 0.58;
    float body = max(0.0, 1.0 - dot(warped, warped));
    float macro = body * smoothstep(0.17, 0.72, billow.r + 0.32 * (billow.g - 0.5));
    if (macro > 0.05 && macro < 0.70) {
        float shell = smoothstep(0.05, 0.16, macro) * (1.0 - smoothstep(0.40, 0.70, macro));
        float wisps = textureLod(spray_billows, uv.yzx * 3.1 + 0.31 * curl, 0.0).g;
        macro *= mix(1.0, smoothstep(0.16, 0.63, wisps), shell * 0.68);
    }
    return body * (0.12 * body + 0.88 * macro);
}

float mist_density(vec3 point, vec3 world, float water_y) {
    float air = mist_air(world.y - water_y);
    if (air <= 0.0) return 0.0;
    if (use_spray_history) {
        vec3 coast = (coast_from_world * vec4(world, 1.0)).xyz;
        air *= smoothstep(SHORE_SOFT_CONTACT_M.x, SHORE_SOFT_CONTACT_M.y, spray_land_gap(coast));
        if (air <= 0.0) return 0.0;
    }
    return air * mist_body_density(point);
}

float mist_light_depth(vec3 point, vec3 light_axis, float height_m, float extinction) {
    float exit_m = max(0.0, spray_sphere_span(point, light_axis).y);
    vec2 travel = exit_m * MIST_LIGHT_PROBE_FRACTIONS;
    vec2 air = smoothstep(vec2(MIST_SURFACE_FADE_M.x), vec2(MIST_SURFACE_FADE_M.y),
        height_m + spray_mist_light_direction.y * travel);
    if (exit_m <= 0.0 || all(lessThanEqual(air, vec2(0.0)))) return 0.0;
    vec2 density = vec2(0.0);
    if (air.x > 0.0) density.x = mist_body_density(point + light_axis * travel.x);
    if (air.y > 0.0) density.y = mist_body_density(point + light_axis * travel.y);
    return 0.5 * exit_m * extinction * dot(air, density);
}

float mist_phase(float cosine, float anisotropy) {
    float denominator = 1.0 + anisotropy * anisotropy - 2.0 * anisotropy * cosine;
    return (1.0 - anisotropy * anisotropy) / (denominator * sqrt(denominator));
}

float mist_dual_phase(float cosine, float width) {
    return mix(mist_phase(cosine, width * MIST_PHASE_LOBES.y),
        mist_phase(cosine, width * MIST_PHASE_LOBES.x), MIST_FORWARD_WEIGHT);
}

MistLighting mist_lighting(SprayRay ray, vec3 point, vec3 light_axis, float distance_m, float extinction, float weight) {
    vec3 world = ray.origin + ray.direction * distance_m;
    float height_m = world.y - spray_contact_or_mist_center.w;
    float light_depth = mist_light_depth(point, light_axis, height_m, extinction);
    float wide_transmittance = exp(-MIST_SECOND_SCATTER_WIDTH * light_depth);
    float direct_transmittance = wide_transmittance * wide_transmittance;
    float cosine = clamp(dot(ray.direction, spray_mist_light_direction), -1.0, 1.0);
    float forward = mist_dual_phase(cosine, 1.0);
    forward /= 1.0 + forward / MIST_FORWARD_PEAK_LIMIT;
    float multiple = MIST_SECOND_SCATTER_WEIGHT * (1.0 - direct_transmittance) * wide_transmittance;
    float direct = forward * direct_transmittance + multiple * mist_dual_phase(cosine, MIST_SECOND_SCATTER_WIDTH);
    float sky = mix(MIST_SKY_FILL.x, MIST_SKY_FILL.y, smoothstep(MIST_SKY_HEIGHT_BLEND.x, MIST_SKY_HEIGHT_BLEND.y, point.y));
    sky *= mix(MIST_SKY_SHADOW.x, MIST_SKY_SHADOW.y, wide_transmittance);
    if (use_spray_history) {
        vec3 coast = (coast_from_world * vec4(world, 1.0)).xyz;
        sky *= mix(0.65, 1.0, smoothstep(0.12, 1.8, min(height_m, spray_land_gap(coast))));
    }
    return MistLighting(direct, weight, mix(1.0, sky, weight));
}

float mist_step_jitter(ivec2 pixel) {
    int slice = int(floor(impact_clock * MIST_NOISE_HZ)) % NOISE_SLICE_SIDE;
    ivec2 tile = ivec2(slice % NOISE_TILE_COLUMNS, slice / NOISE_TILE_COLUMNS);
    return 0.5 + 0.38 * (texelFetch(mist_blue_noise, tile * NOISE_SLICE_SIDE + pixel % NOISE_SLICE_SIDE, 0).r - 0.5);
}

struct MistColumn {
    float depth;
    float front_m;
    vec2 moment;
};

float mist_ray_density(SprayRay ray, vec3 origin, vec3 direction, float distance_m) {
    return mist_density(origin + direction * distance_m, ray.origin + ray.direction * distance_m, spray_contact_or_mist_center.w);
}

MistColumn mist_column(SprayRay ray, vec3 origin, vec3 direction, vec2 span, float extinction, float jitter, bool lit) {
    MistColumn column = MistColumn(0.0, span.y, vec2(0.0));
    int steps = span.x < MIST_LIGHT_RANGE_M.x ? MIST_NEAR_STEPS : MIST_FAR_STEPS;
    float step_m = (span.y - span.x) / float(steps);
    float optical_step = extinction * step_m;
    for (int i = 0; i < steps; i++) {
        float distance_m = span.x + (float(i) + jitter) * step_m;
        float density = mist_ray_density(ray, origin, direction, distance_m);
        float segment = optical_step * density;
        if (lit) {
            // A front-weighted point lets the whole ray share two light probes without shading the empty proxy.
            float attenuation = 1.0 + column.depth + 0.5 * segment;
            column.moment += vec2(distance_m, 1.0) * (segment / (attenuation * attenuation));
        }
        column.depth += segment;
        if (density > MIN_SPRAY_ALPHA && column.front_m == span.y) {
            float before = max(span.x, distance_m - 0.5 * step_m);
            column.front_m = mist_ray_density(ray, origin, direction, before) > MIN_SPRAY_ALPHA ? before : distance_m;
        }
    }
    return column;
}

MistTrace trace_mist(SprayRay ray, vec3 origin, vec3 direction, vec2 span, vec3 light_axis, float light_weight,
        ivec2 pixel, float envelope) {
    MistTrace trace = MistTrace(0.0, span.y, MistLighting(0.0, 0.0, 1.0));
    if (span.y <= span.x) return trace;
    float extinction = lane == SURGE_VEIL ? mix(VEIL_EXTINCTION_PER_M.x, VEIL_EXTINCTION_PER_M.y, throw_scale)
        : mix(MIST_EXTINCTION_PER_M.x, MIST_EXTINCTION_PER_M.y, strength);
    MistColumn column = mist_column(ray, origin, direction, span, extinction, mist_step_jitter(pixel), light_weight > 0.0);
    trace.front_m = column.front_m;
    trace.opacity = 1.0 - exp(-column.depth);
    if (light_weight > 0.0 && trace.opacity > MIN_SPRAY_ALPHA && trace.opacity * envelope * spray_activity >= MIN_SPRAY_ALPHA) {
        float scatter_m = column.moment.x / column.moment.y;
        trace.light = mist_lighting(ray, origin + direction * scatter_m, light_axis, scatter_m, extinction, light_weight);
    }
    return trace;
}

MistTrace integrate_mist(SprayRay ray, float opaque_range, mat3 view_from_world, ivec2 pixel, float envelope) {
    vec3 inverse_radii = 1.0 / spray_uv_or_mist_radii;
    mat3 axes = transpose(sheet_frame);
    vec3 origin = (axes * (ray.view_origin - spray_contact_or_mist_center.xyz)) * inverse_radii;
    vec3 direction = (axes * ray.view_direction) * inverse_radii;
    vec2 span = spray_sphere_span(origin, direction);
    span = vec2(max(0.0, span.x), min(opaque_range, span.y));
    float light_weight = 0.0;
    vec3 light_axis = vec3(0.0);
    if (use_spray_mist_scattering && dot(spray_mist_light_direction, spray_mist_light_direction) > 0.0) {
        light_weight = 1.0 - smoothstep(MIST_LIGHT_RANGE_M.x, MIST_LIGHT_RANGE_M.y, span.x);
        light_axis = (axes * view_from_world * spray_mist_light_direction) * inverse_radii;
    }
    return trace_mist(ray, origin, direction, span, light_axis, light_weight, pixel, envelope);
}
