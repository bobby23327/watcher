shader_type particles;
render_mode disable_velocity, disable_force;
#include "wind/airflow.gdshaderinc"
#include "wind/ribbon_weather.gdshaderinc"
#include "wind/ribbon_clearance.gdshaderinc"
#include "wind/ribbon_steering.gdshaderinc"

uniform vec3 birth_extents = vec3(30.0, 7.0, 30.0);
uniform vec2 scale_range = vec2(0.5, 1.4);
uniform float terminal_speed = 14.0;
uniform float wind_seconds;

const vec2 FALL_SPEED_RATIO = vec2(0.78, 1.18);

float draw_random(inout uint state) {
    state = state * 1664525u + 1013904223u;
    uint bits = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return float((bits >> 22u) ^ bits) / 4294967296.0;
}

void start() {
    uint seed = (NUMBER + 1u) * 747796405u ^ RANDOM_SEED;
    ACTIVE = draw_random(seed) < AMOUNT_RATIO;
    vec3 offset;
    offset.x = draw_random(seed);
    offset.y = draw_random(seed);
    offset.z = draw_random(seed);
    TRANSFORM = mat4(1.0);
    TRANSFORM[3].xyz = EMISSION_TRANSFORM[3].xyz + (offset * 2.0 - 1.0) * birth_extents;
    float size_sample = draw_random(seed);
    CUSTOM.x = mix(scale_range.x, scale_range.y, size_sample);
    CUSTOM.y = terminal_speed * mix(FALL_SPEED_RATIO.x, FALL_SPEED_RATIO.y, size_sample);
    CUSTOM.z = draw_random(seed) * 2.0 - 1.0;
    VELOCITY = vec3(air_velocity.x, -CUSTOM.y, air_velocity.y);
    CUSTOM.w = length(VELOCITY);
}

void process() {
    vec3 point = TRANSFORM[3].xyz;
    vec2 wind = wind_at(point);
    float gale = smoothstep(11.0, 20.0, length(wind));
    vec3 air = vec3(wind.x, 0.0, wind.y);
    if (gale > 0.0) {
        vec3 wake = airflow_for_wind(point, wind_seconds, wind);
        float pressure;
        vec3 bent = steered_wind(point, wake, CUSTOM.z, pressure);
        // A headwall converts horizontal momentum into lift before drops enter the rock.
        bent.y += pressure * length(wind) * 0.54;
        air = mix(air, bent, gale);
    }
    vec3 target = air - vec3(0.0, CUSTOM.y, 0.0);
    VELOCITY = mix(VELOCITY, target, 1.0 - exp(-DELTA * 9.0));
    CUSTOM.w = length(VELOCITY);
    vec3 along = normalize(VELOCITY + vec3(0.0, 0.00001, 0.0));
    vec3 side = normalize(cross(along, abs(along.x) < 0.9 ? vec3(1, 0, 0) : vec3(0, 0, 1)));
    TRANSFORM[0].xyz = side * CUSTOM.x;
    TRANSFORM[1].xyz = along * CUSTOM.x;
    TRANSFORM[2].xyz = cross(side, along) * CUSTOM.x;
    TRANSFORM[3].xyz += VELOCITY * DELTA;
}
