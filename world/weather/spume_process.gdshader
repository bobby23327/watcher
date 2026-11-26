shader_type particles;
render_mode disable_velocity, disable_force;
#include "res://world/weather/wind/airflow.gdshaderinc"
#include "res://world/weather/wind/ribbon_weather.gdshaderinc"
#include "res://world/weather/wind/ribbon_clearance.gdshaderinc"

uniform vec2 observer_heading = vec2(0.0, -1.0);
uniform float sea_activity = 1.0;
const float PATCH_REACH_M = 53.0;
const int SOURCE_ATTEMPTS = 3;
const vec2 GUST_SELECTION = vec2(0.35, 0.80);
const vec2 GUST_SCATTER_M = vec2(1.3, 2.4);
const float WATER_VELOCITY_INTERVAL_S = 0.045;
#include "res://world/weather/spindrift_sources.gdshaderinc"

uniform float wind_seconds;
uniform int pane_count = 0;
uniform mat4 world_to_glass;
uniform vec4 pane_edges[16];
uniform vec2 pane_limits[16];
uniform vec3 glazing_bounds;
const float SPUME_RADIUS = 0.075;
const float CONTACT_STANDOFF = 0.09;

bool hit_glass(vec3 a, vec3 b, out vec3 normal, out float when) {
    if (pane_count == 0) return false;
    vec3 start_p = (world_to_glass * vec4(a, 1.0)).xyz;
    vec3 end_p = (world_to_glass * vec4(b, 1.0)).xyz;
    if (min(start_p.y, end_p.y) > glazing_bounds.z || max(start_p.y, end_p.y) < glazing_bounds.y
        || min(length(start_p.xz), length(end_p.xz)) > glazing_bounds.x + distance(a, b)) return false;
    float closest = 2.0;
    for (int i = 0; i < pane_count; ++i) {
        vec2 edge = pane_edges[i].zw - pane_edges[i].xy;
        vec2 face = normalize(vec2(-edge.y, edge.x));
        float side = dot(start_p.xz - pane_edges[i].xy, face);
        float end_side = dot(end_p.xz - pane_edges[i].xy, face);
        if (side * end_side >= 0.0) continue;
        float t = side / (side - end_side);
        vec3 hit = mix(start_p, end_p, t);
        float u = dot(hit.xz - pane_edges[i].xy, edge) / dot(edge, edge);
        if (t >= closest || u < 0.0 || u > 1.0 || hit.y < pane_limits[i].x || hit.y > pane_limits[i].y) continue;
        closest = t;
        normal = transpose(mat3(world_to_glass)) * vec3(face.x, 0.0, face.y) * sign(side);
    }
    when = closest;
    return closest <= 1.0;
}

vec3 terrain_contact(vec3 a, vec3 b, out vec3 normal) {
    vec3 low = a, high = b;
    for (int i = 0; i < 4; ++i) {
        vec3 middle = (low + high) * 0.5;
        if (coastal_obstacle_gap(middle) > SPUME_RADIUS) low = middle; else high = middle;
    }
    vec2 slope = vec2(coastal_obstacle_gap(low + vec3(0.3, 0.0, 0.0)) - coastal_obstacle_gap(low - vec3(0.3, 0.0, 0.0)),
                      coastal_obstacle_gap(low + vec3(0.0, 0.0, 0.3)) - coastal_obstacle_gap(low - vec3(0.0, 0.0, 0.3)));
    normal = normalize(vec3(slope.x, 0.6, slope.y));
    return low + normal * CONTACT_STANDOFF;
}

bool near_glazing(vec3 point) {
    if (pane_count == 0) return false;
    vec3 local = (world_to_glass * vec4(point, 1.0)).xyz;
    return local.y >= glazing_bounds.y - SPUME_RADIUS && local.y <= glazing_bounds.z + SPUME_RADIUS
        && length(local.xz) < glazing_bounds.x + 1.4;
}

bool hit_terrain(vec3 a, vec3 b, out vec3 contact, out vec3 normal) {
    if (inverse_map_span <= 0.0) return false;
    int steps = clamp(int(ceil(distance(a, b) / 0.45)), 1, 12);
    vec3 previous = a;
    for (int i = 1; i <= steps; ++i) {
        vec3 point = mix(a, b, float(i) / float(steps));
        if (!near_glazing(point) && coastal_obstacle_gap(point) <= SPUME_RADIUS) {
            contact = terrain_contact(previous, point, normal);
            return true;
        }
        previous = point;
    }
    return false;
}

void start() {
    uint seed = mix_bits(NUMBER + RANDOM_SEED);
    SurfaceParcel parcel;
    ACTIVE = find_breaker((coast_from_world * EMISSION_TRANSFORM[3]).xz,
        normalize(ocean_wind), mix_bits(NUMBER / 4u + RANDOM_SEED), seed, parcel);
    if (ACTIVE) {
        vec3 site = (inverse(coast_from_world) * vec4(parcel.position + vec3(0.0, 0.18, 0.0), 1.0)).xyz;
        vec2 wind = wind_at(site);
        ACTIVE = length(wind) > 13.0 && coastal_obstacle_gap(site) > SPUME_RADIUS;
        float spin = draw_random(seed);
        bool kelp = draw_random(seed) < 0.18 && surveyed_shore_distance(parcel.position.xz) < 9.0;
        TRANSFORM = mat4(1.0);
        TRANSFORM[3].xyz = site;
        CUSTOM = vec4(spin, 0.0, 0.0, kelp ? 1.0 : 0.0);
        float kick = draw_random(seed);
        VELOCITY = vec3(wind.x * 0.26, 2.6 + 3.8 * kick, wind.y * 0.26);
        COLOR = vec4(kick, 0.58 + 0.41 * spin, 0.0, 1.0);
    }
}

void process() {
    if (ACTIVE && !RESTART) {
        CUSTOM.z += DELTA;
        vec3 here = TRANSFORM[3].xyz;
        vec3 air = airflow_for_wind(here, wind_seconds, wind_at(here));
        if (CUSTOM.y > 0.0) {
            CUSTOM.y -= DELTA;
            if (CUSTOM.y <= 0.0) {
                // Release along the face with enough separation to avoid catching the same facet twice.
                VELOCITY = air - VELOCITY * min(0.0, dot(air, VELOCITY)) + 2.8 * VELOCITY;
                CUSTOM.y = -0.20;
            }
        } else {
            float speed = length(air.xz);
            vec2 heading = air.xz / max(0.001, speed);
            float barrier = coastal_obstacle_gap(here + vec3(heading.x, 0.0, heading.y) * 2.4);
            float lift = (1.0 - smoothstep(-1.0, 2.0, barrier)) * speed * (0.38 + 0.32 * CUSTOM.x);
            vec3 target = vec3(air.x, air.y + lift - mix(1.1, 2.1, CUSTOM.w), air.z);
            VELOCITY = mix(VELOCITY, target, 1.0 - exp(-2.1 * DELTA));
            vec3 next = here + VELOCITY * DELTA;
            vec3 normal = vec3(0.0, 1.0, 0.0);
            float hit = 0.0;
            bool caught = false;
            if (hit_glass(here, next, normal, hit)) {
                next = mix(here, next, hit) + normal * CONTACT_STANDOFF;
                caught = true;
            } else {
                vec3 contact;
                if (hit_terrain(here, next, contact, normal)) {
                    next = contact;
                    caught = true;
                }
            }
            if (caught && CUSTOM.y >= 0.0) {
                CUSTOM.y = 0.18 + 0.42 * CUSTOM.x;
                VELOCITY = normal;
            } else if (CUSTOM.y < 0.0) {
                if (caught) VELOCITY -= normal * min(0.0, dot(VELOCITY, normal));
                CUSTOM.y = min(0.0, CUSTOM.y + DELTA);
            }
            TRANSFORM[3].xyz = next;
        }
        vec3 local = (coast_from_world * TRANSFORM[3]).xyz;
        ACTIVE = CUSTOM.z < COLOR.g * LIFETIME;
        if (ACTIVE && CUSTOM.y <= 0.0 && local.y < 7.0 + tide_mean_height(local.xz, local.xz)
            && surveyed_shore_distance(local.xz) > 0.0) {
            vec2 source = local.xz;
            ACTIVE = local.y > track_surface(local, swell_grid_span_at(source), source) - 0.06;
        }
    }
}
